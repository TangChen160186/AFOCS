using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Text;
using AFOCS.Devices.OpticalPowerMeters;
using AFOCS.Devices.OpticalSwitch;
using AFOCS.Infrastructure;
using Serilog;

namespace AFOCS.Devices.IspBoard;

/// <summary>
/// ISP Board 设备实现 —— 通过 ISPBoard.dll (C++ wrapper) 与 NI-VISA 硬件通信。
/// 单一设备实例，内部管理左右两个工位的轮询。
/// 内存约定：
///   - C++ 端用 CoTaskMemAlloc 分配的输出（errorInfo, appNames, deviceVisa），C# 用 Marshal.FreeCoTaskMem 释放。
///   - C# 端用 Marshal.AllocHGlobal 分配数值缓冲区（dataIn, dataOut 等），用完释放。
/// </summary>
[Export(typeof(IIspBoardDevice))]
[Description("ISP Board")]
public class IspBoardDevice : IIspBoardDevice
{
    private readonly IConfigService _configService;
    private readonly ILogger _logger;
    private readonly IOpticalSwitch _opticalSwitch;

    /// <summary>
    /// 硬件访问互斥闸（左右工位各一把）：同一工位的 DUT 读 / 写 / 扫描串行，
    /// 但左右工位互不阻塞，可并行访问各自的 NI-VISA 设备。
    /// 用 SemaphoreSlim(1,1) 而非 ReaderWriterLockSlim：硬件不支持并行读，
    /// 且 SemaphoreSlim 的 WaitAsync 可跨 await、不阻塞线程。
    /// </summary>
    private readonly SemaphoreSlim _hwGateLeft = new(1, 1);
    private readonly SemaphoreSlim _hwGateRight = new(1, 1);

    /// <summary>
    /// 公式计算互斥闸：FormularCalc 为 LabVIEW 无重入 VI，需全局串行；
    /// 但公式计算极快，不影响左右工位的硬件并行。
    /// </summary>
    private readonly SemaphoreSlim _formulaGate = new(1, 1);

    private CancellationTokenSource? _ctsLeft;
    private CancellationTokenSource? _ctsRight;
    private bool _initialized;

    public bool IsMonitoringLeft { get; private set; }
    public bool IsMonitoringRight { get; private set; }

    /// <inheritdoc/>
    public bool IsMonitoring(WorkPos workPos)
        => (workPos.HasFlag(WorkPos.Left) && IsMonitoringLeft)
        || (workPos.HasFlag(WorkPos.Right) && IsMonitoringRight);

    /// <summary>取指定工位的硬件闸（调用方须保证传入单个工位）</summary>
    private SemaphoreSlim GetGate(WorkPos workPos)
        => workPos == WorkPos.Left ? _hwGateLeft : _hwGateRight;
    public bool IsConnected => _initialized;
    public WorkPos WorkPos => WorkPos.Left | WorkPos.Right;

    /// <inheritdoc/>
    public event EventHandler<RspData[]>? RspDataUpdated;

    /// <inheritdoc/>
    public event EventHandler<MpdData[]>? MpdDataUpdated;

    /// <inheritdoc/>
    public event EventHandler<IpsnData>? IpsnDataUpdated;

    [ImportingConstructor]
    public IspBoardDevice(IConfigService configService, ILogger logger, IOpticalSwitch opticalSwitch)
    {
        _configService = configService;
        _logger = logger;
        _opticalSwitch = opticalSwitch;
    }

    // ====================================================================
    // IDevice 接口
    // ====================================================================

    public async Task<Result> InitializeAsync(CancellationToken token = default)
    {
        var config = await _configService.LoadAsync<IspBoardConfig>();
        config ??= new IspBoardConfig();
        await _configService.SaveAsync(config);
        var r = await InitializeAsync(config.ProductCfgFilePath, token);
        return r.IsSuccess
            ? Result.Success(r.Message)
            : Result.Fail(r.Code, r.Message, r.Exception);
    }

    public async Task<Result<IspInitResult>> InitializeAsync(string productCfgFilePath, CancellationToken token = default)
    {
        if (_initialized)
        {
            _logger.Warning("ISP Board 已初始化");
            return Result<IspInitResult>.Fail("设备已初始化");
        }

        Result<IspInitResult> result;

        try
        {
            IspBoardNative.IspInterfaceInitialEx_c(
                productCfgFilePath,
                out IntPtr appNamesPtr, out uint appNameCount,
                out IntPtr deviceVisaPtr, out uint deviceVisaCount,
                out IntPtr errPtr, out ushort errSize);

            string? err = IspBoardNative.ReadError(errPtr, errSize);
            if (err != null)
                return Result<IspInitResult>.Fail(err);

            var appNames = IspBoardNative.ReadStrArray(appNamesPtr, appNameCount);
            var visas = IspBoardNative.ReadStrArray(deviceVisaPtr, deviceVisaCount);
            _initialized = true;

            _logger.Information("ISP Board 初始化成功，应用: [{apps}]，VISA: [{visas}]",
                string.Join(", ", appNames), string.Join(", ", visas));

            result = Result<IspInitResult>.Success(new IspInitResult
            {
                AppNames = appNames, 
                DeviceVisaAddresses = visas
            });
        }
        catch (DllNotFoundException ex)
        {
            _logger.Error(ex, "ISPBoard.dll 未找到");
            result = Result<IspInitResult>.Fail("ISPBoard.dll 未找到", ex);
        }
        catch (EntryPointNotFoundException ex)
        {
            _logger.Error(ex, "ISPBoard.dll 导出函数未找到");
            result = Result<IspInitResult>.Fail("ISPBoard.dll 接口不匹配", ex);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "ISP Board 初始化异常");
            result = Result<IspInitResult>.Fail($"初始化异常: {ex.Message}", ex);
        }

        if (result.IsSuccess)
            StartMonitoring(WorkPos.Left | WorkPos.Right);

        return result;
    }

    public Task<Result> StopAsync(CancellationToken token = default)
    {
        StopMonitoring(WorkPos.Left | WorkPos.Right);

        _initialized = false;
        _logger.Information("ISP Board 已停止");
        return Task.FromResult(Result.Success());
    }

    public async Task<Result> ReConnectAsync(CancellationToken token = default)
    {
        await StopAsync(token);
        return await InitializeAsync(token);
    }

    // ====================================================================
    // DUT 寄存器读写
    // ====================================================================

    public async Task<Result<ushort[]>> DutReadWriteAsync(
        uint devIndex, byte dutSlot, byte dutChannel,
        string appName, byte operation, ushort[]? dataIn = null, ushort dataOutCount = 256)
    {
        if (!_initialized) return Result<ushort[]>.Fail("设备未初始化");

        var gate = await ResolveGateAsync(devIndex);
        await gate.WaitAsync();
        try
        {
            return DutReadWriteCore(devIndex, dutSlot, dutChannel, appName, operation, dataIn, dataOutCount);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>根据设备索引解析所属工位的硬件闸；无法匹配时回退到左工位并告警。</summary>
    private async Task<SemaphoreSlim> ResolveGateAsync(uint devIndex)
    {
        var config = await _configService.LoadAsync<IspBoardConfig>();
        if (config?.Right.DeviceId == devIndex)
            return _hwGateRight;
        if (config?.Left.DeviceId == devIndex)
            return _hwGateLeft;

        _logger.Warning("设备索引 {devIndex} 未匹配任何工位（左 {left} / 右 {right}），回退到左工位闸",
            devIndex, config?.Left.DeviceId, config?.Right.DeviceId);
        return _hwGateLeft;
    }

    /// <summary>DUT 寄存器读写（调用方需持有对应工位的硬件闸）</summary>
    private Result<ushort[]> DutReadWriteCore(
        uint devIndex, byte dutSlot, byte dutChannel,
        string appName, byte operation, ushort[]? dataIn, ushort dataOutCount)
    {
        IntPtr dataInPtr = IntPtr.Zero, dataOutPtr = IntPtr.Zero;
        try
        {
            (dataInPtr, ushort dataInLen) = IspBoardNative.AllocUInt16Buf(dataIn);
            dataOutPtr = IspBoardNative.AllocHGlobal(dataOutCount * 2);
            ushort actualCount = dataOutCount;

            IspBoardNative.IspDutReadWriteEx(
                devIndex, dutSlot, dutChannel, appName, operation,
                dataInPtr, dataInLen,
                dataOutPtr, ref actualCount,
                out IntPtr errPtr, out ushort errSize);

            string? err = IspBoardNative.ReadError(errPtr, errSize);
            if (err != null) return Result<ushort[]>.Fail(err);

            var result = IspBoardNative.ReadUInt16Array(dataOutPtr, actualCount);
            return Result<ushort[]>.Success(result);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "DUT ReadWrite 异常");
            return Result<ushort[]>.Fail(ex.Message, ex);
        }
        finally
        {
            IspBoardNative.FreeHGlobal(dataInPtr);
            IspBoardNative.FreeHGlobal(dataOutPtr);
        }
    }

    // ====================================================================
    // 公式计算
    // ====================================================================

    public Task<Result<double>> FormularCalcAsync(string appName, double[] dataIn)
    {
        if (!_initialized) return Task.FromResult(Result<double>.Fail("设备未初始化"));
        return Task.FromResult(FormularCalcCore(appName, dataIn));
    }

    /// <summary>公式计算（内部由 <see cref="_formulaGate"/> 串行，调用方无需持锁）</summary>
    private Result<double> FormularCalcCore(string appName, double[] dataIn)
    {
        IntPtr dataInPtr = IntPtr.Zero;
        _formulaGate.Wait();
        try
        {
            (dataInPtr, ushort dataInLen) = IspBoardNative.AllocDoubleBuf(dataIn);

            IspBoardNative.IspFormularCalc(
                appName,
                dataInPtr, dataInLen,
                out double result,
                out IntPtr errPtr, out ushort errSize);

            string? err = IspBoardNative.ReadError(errPtr, errSize);
            if (err != null) return Result<double>.Fail(err);

            return Result<double>.Success(result);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "FormularCalc 异常");
            return Result<double>.Fail(ex.Message, ex);
        }
        finally
        {
            IspBoardNative.FreeHGlobal(dataInPtr);
            _formulaGate.Release();
        }
    }

    // ====================================================================
    // 加热器扫描
    // ====================================================================

    public async Task<Result<(ushort[] MpdOutADC, ushort[] MpdInADC)>> HeaterScanAsync(
        uint devIndex, byte dutSlot, byte dutChannel,
        string appName, ushort[] dataIn, ushort mpdOutCount = 256, ushort mpdInCount = 256)
    {
        if (!_initialized) return Result<(ushort[], ushort[])>.Fail("设备未初始化");

        // 加热器扫描会写入 DAC / 触发扫描，与同工位的其他操作互斥（受该工位闸串行）
        var gate = await ResolveGateAsync(devIndex);
        await gate.WaitAsync();
        try
        {
            return HeaterScanCore(devIndex, dutSlot, dutChannel, appName, dataIn, mpdOutCount, mpdInCount);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>加热器扫描（调用方需持有对应工位的硬件闸）</summary>
    private Result<(ushort[] MpdOutADC, ushort[] MpdInADC)> HeaterScanCore(
        uint devIndex, byte dutSlot, byte dutChannel,
        string appName, ushort[] dataIn, ushort mpdOutCount, ushort mpdInCount)
    {
        IntPtr dataInPtr = IntPtr.Zero, mpdOutPtr = IntPtr.Zero, mpdInPtr = IntPtr.Zero;
        try
        {
            (dataInPtr, ushort dataInLen) = IspBoardNative.AllocUInt16Buf(dataIn);
            mpdOutPtr = IspBoardNative.AllocHGlobal(mpdOutCount * 2);
            mpdInPtr = IspBoardNative.AllocHGlobal(mpdInCount * 2);
            ushort actualMpdOutCount = mpdOutCount;
            ushort actualMpdInCount = mpdInCount;

            IspBoardNative.IspDutHeaterScanEx(
                devIndex, dutSlot, dutChannel, appName,
                dataInPtr, dataInLen,
                mpdOutPtr, ref actualMpdOutCount,
                mpdInPtr, ref actualMpdInCount,
                out IntPtr errPtr, out ushort errSize);

            string? err = IspBoardNative.ReadError(errPtr, errSize);
            if (err != null) return Result<(ushort[], ushort[])>.Fail(err);

            var mpdOut = IspBoardNative.ReadUInt16Array(mpdOutPtr, actualMpdOutCount);
            var mpdIn = IspBoardNative.ReadUInt16Array(mpdInPtr, actualMpdInCount);
            return Result<(ushort[], ushort[])>.Success((mpdOut, mpdIn));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "HeaterScan 异常");
            return Result<(ushort[], ushort[])>.Fail(ex.Message, ex);
        }
        finally
        {
            IspBoardNative.FreeHGlobal(dataInPtr);
            IspBoardNative.FreeHGlobal(mpdOutPtr);
            IspBoardNative.FreeHGlobal(mpdInPtr);
        }
    }

    // ====================================================================
    // 加热器电压扫描调校
    // ====================================================================

    public async Task<Result<HeaterScanResult>> HeaterScanTuneAsync(
        WorkPos workPos, double startVoltage, double endVoltage,
        double stepVoltage, int channelCount, CancellationToken token = default)
    {
        if (!_initialized) return Result<HeaterScanResult>.Fail("设备未初始化");

        try
        {
            var config = await _configService.LoadAsync<IspBoardConfig>() ?? new IspBoardConfig();
            var ws = workPos == WorkPos.Left ? config.Left : config.Right;
            var dev = (uint)ws.DeviceId;
            var slot = (byte)ws.DutSlot;
            var heaterDacFormulaAppName = config.HeaterDacFormulaAppName;
            var heaterDacScanAppName = config.HeaterDacScanAppName;
            var heaterDacWriteAppName = config.HeaterDacWriteAppName;

            if (channelCount <= 0) return Result<HeaterScanResult>.Fail("通道数必须大于 0");
            if (stepVoltage <= 0) return Result<HeaterScanResult>.Fail("扫描步长必须大于 0");
            if (endVoltage < startVoltage) return Result<HeaterScanResult>.Fail("结束电压不能小于开始电压");

            // 1. 按开始/结束电压与步长生成所有电压点（含结束电压）
            var voltages = new List<double>();
            double v = startVoltage;
            while (v < endVoltage - 1e-9)
            {
                voltages.Add(v);
                v += stepVoltage;
            }
            voltages.Add(endVoltage);

            // 2+3. 整个“电压转DAC + 逐通道扫描 + 写入”过程独占该工位硬件闸，
            //      保证期间同工位没有其他操作插入；闸内全部为同步调用（无 await）。
            var bestDac = new ushort[channelCount];
            var bestMpdOut = new double[channelCount];

            var gate = GetGate(workPos);
            await gate.WaitAsync(token);
            try
            {
                // 2. 每个电压点经 HeaterDAC_W 公式转成 DAC 值
                var dataIn = new ushort[voltages.Count];
                for (int i = 0; i < voltages.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var calc = FormularCalcCore(heaterDacFormulaAppName, [voltages[i]]);
                    if (!calc.IsSuccess)
                        return Result<HeaterScanResult>.Fail($"电压 {voltages[i]} 转 DAC 失败: {calc.Message}");
                    dataIn[i] = (ushort)Math.Round(calc.Data);
                }

                // 3. 先扫描所有通道，得到每个通道的最佳 DAC 与最佳 MPDOut（不写入）
                for (int chIdx = 1; chIdx <= channelCount; chIdx++)
                {
                    token.ThrowIfCancellationRequested();
                    var ch = (byte)chIdx;

                    // 扫描当前通道：得到每个 DAC 点对应的 MPD_OUT / MPD_IN 原始 ADC 值
                    var scan = HeaterScanCore(dev, slot, ch, heaterDacScanAppName, dataIn, mpdOutCount: 256, mpdInCount: 256);
                    if (!scan.IsSuccess)
                        return Result<HeaterScanResult>.Fail($"通道 {chIdx} 加热器扫描失败: {scan.Message}");

                    var (mpdOutAdc, mpdInAdc) = scan.Data;
                    if (mpdOutAdc.Length < 1 || mpdInAdc.Length < 1)
                        return Result<HeaterScanResult>.Fail($"通道 {chIdx} 扫描未返回结果");

                    // 将扫描得到的 MPD_OUT 原始 ADC 值逐个经公式转换为 double 物理值，
                    // 再以转换后的值确定最佳 DAC 工作点（与实时读取 MPD_OUT 的处理保持一致）
                    var mpdOutValues = new double[mpdOutAdc.Length];
                    for (int i = 0; i < mpdOutAdc.Length; i++)
                    {
                        var calcMpd = FormularCalcCore(config.MpdOutFormulaAppName, [mpdOutAdc[i]]);
                        if (!calcMpd.IsSuccess)
                            return Result<HeaterScanResult>.Fail($"通道 {chIdx} MPD_OUT 转读数失败: {calcMpd.Message}");
                        mpdOutValues[i] = calcMpd.Data;
                    }

                    var maxMpdOutValue = mpdOutValues.Max();
                    var maxMpdOutIndex = Array.IndexOf(mpdOutValues, maxMpdOutValue);

                    bestDac[chIdx - 1] = dataIn[maxMpdOutIndex];
                    bestMpdOut[chIdx - 1] = maxMpdOutValue;
                }

                // 4. 扫描完成后，统一写入每个通道的最佳 DAC 到 HeaterDAC_P
                for (int chIdx = 1; chIdx <= channelCount; chIdx++)
                {
                    token.ThrowIfCancellationRequested();
                    var ch = (byte)chIdx;

                    var write = DutReadWriteCore(dev, slot, ch, heaterDacWriteAppName,
                        operation: 1, dataIn: [bestDac[chIdx - 1]], dataOutCount: 256);
                    if (!write.IsSuccess)
                        return Result<HeaterScanResult>.Fail($"通道 {chIdx} 写入 {heaterDacWriteAppName} 失败: {write.Message}");
                }
            }
            finally
            {
                gate.Release();
            }

            _logger.Information("加热器电压扫描完成：{pos} {chCount} 通道，电压 {start}~{end}V 步长 {step}V，"
                + "最佳DAC=[{dac}]，最佳MPDOut=[{mpd}]",
                workPos, channelCount, startVoltage, endVoltage, stepVoltage,
                string.Join(",", bestDac), string.Join(",", bestMpdOut));

            return Result<HeaterScanResult>.Success(new HeaterScanResult
            {
                BestDac = bestDac,
                BestMpdOut = bestMpdOut,
            });
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "加热器电压扫描调校异常");
            return Result<HeaterScanResult>.Fail(ex.Message, ex);
        }
    }

    // ====================================================================
    // 实时读取
    // ====================================================================

    public async Task<Result<RspData[]>> ReadRspAsync(WorkPos workPos, CancellationToken token = default)
    {
        if (!_initialized) return Result<RspData[]>.Fail("设备未初始化");

        try
        {
            token.ThrowIfCancellationRequested();
            var config = await _configService.LoadAsync<IspBoardConfig>() ?? new IspBoardConfig();
            var ws = workPos == WorkPos.Left ? config.Left : config.Right;

            var switchStatus = _opticalSwitch.GetChannelStatus();
            var channelLight = await ResolveChannelLightAsync(workPos, switchStatus);
            int chCount = channelLight.Length;
            if (chCount == 0)
                return Result<RspData[]>.Success([]);

            ushort dataOutCount = (ushort)(chCount * 2);
            var dev = (uint)ws.DeviceId;
            var slot = (byte)ws.DutSlot;
            var ch = (byte)ws.DutChannel;

            // 只读取 RxADC 一路，避免额外的 MPD_IN/MPD_OUT/IPSN 读取
            // 读取期间仅占用本工位的硬件闸，不影响另一工位
            var gate = GetGate(workPos);
            await gate.WaitAsync(token);
            Result<ushort[]> rxResult;
            try
            {
                rxResult = DutReadWriteCore(dev, slot, ch,
                    config.RxAdcAppName, operation: 0, dataIn: null, dataOutCount: dataOutCount);
            }
            finally
            {
                gate.Release();
            }
            var rxOk = rxResult.IsSuccess && rxResult.Data.Length >= chCount * 2;

            var rspArray = new RspData[chCount];
            for (int i = 0; i < chCount; i++)
            {
                token.ThrowIfCancellationRequested();
                double rsp = 0;
                if (rxOk)
                {
                    double rxAdc = CombineHighLow(rxResult.Data[i * 2], rxResult.Data[i * 2 + 1]);
                    var calc = await FormularCalcAsync(config.RxAdcFormulaAppName, [rxAdc, channelLight[i]]);
                    if (calc.IsSuccess) rsp = calc.Data;
                }
                rspArray[i] = new RspData(workPos, i, rsp);
            }

            return Result<RspData[]>.Success(rspArray);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "实时读取 RSP 异常");
            return Result<RspData[]>.Fail(ex.Message, ex);
        }
    }

    public async Task<Result<string>> ReadIpsnAsync(WorkPos workPos, CancellationToken token = default)
    {
        if (!_initialized) return Result<string>.Fail("设备未初始化");

        try
        {
            token.ThrowIfCancellationRequested();
            var config = await _configService.LoadAsync<IspBoardConfig>() ?? new IspBoardConfig();
            var ws = workPos == WorkPos.Left ? config.Left : config.Right;
            var dev = (uint)ws.DeviceId;
            var slot = (byte)ws.DutSlot;
            var ch = (byte)ws.DutChannel;

            var gate = GetGate(workPos);
            await gate.WaitAsync(token);
            Result<ushort[]> ipsnResult;
            try
            {
                ipsnResult = DutReadWriteCore(dev, slot, ch,
                    config.IpsnAppName, operation: 0, dataIn: null, dataOutCount: 256);
            }
            finally
            {
                gate.Release();
            }

            if (!ipsnResult.IsSuccess)
                return Result<string>.Fail(ipsnResult.Message);

            if (ipsnResult.Data is not { Length: > 0 })
                return Result<string>.Fail("IPSN 读取结果为空");

            // IPSN: ushort[] → ASCII 字符串（与轮询解码一致）
            var ipsnText = Encoding.ASCII.GetString(
                ipsnResult.Data.Select(v => (byte)(v & 0xFF)).ToArray()
            ).TrimEnd('\0');

            return Result<string>.Success(ipsnText);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "实时读取 IPSN 异常");
            return Result<string>.Fail(ex.Message, ex);
        }
    }

    public Task<Result<double[]>> ReadMpdInAsync(WorkPos workPos, CancellationToken token = default)
        => ReadMpdRegisterAsync(workPos, useMpdIn: true, token);

    public Task<Result<double[]>> ReadMpdOutAsync(WorkPos workPos, CancellationToken token = default)
        => ReadMpdRegisterAsync(workPos, useMpdIn: false, token);

    /// <summary>读取单路 MPD（IN 或 OUT）并逐通道经公式转换，返回数组下标即通道号（0 起）。</summary>
    private async Task<Result<double[]>> ReadMpdRegisterAsync(WorkPos workPos, bool useMpdIn, CancellationToken token)
    {
        if (!_initialized) return Result<double[]>.Fail("设备未初始化");

        try
        {
            token.ThrowIfCancellationRequested();
            var config = await _configService.LoadAsync<IspBoardConfig>() ?? new IspBoardConfig();
            var ws = workPos == WorkPos.Left ? config.Left : config.Right;

            var switchStatus = _opticalSwitch.GetChannelStatus();
            var channelLight = await ResolveChannelLightAsync(workPos, switchStatus);
            int chCount = channelLight.Length;
            if (chCount == 0)
                return Result<double[]>.Success([]);

            ushort dataOutCount = (ushort)(chCount * 2);
            var dev = (uint)ws.DeviceId;
            var slot = (byte)ws.DutSlot;
            var ch = (byte)ws.DutChannel;

            var appName = useMpdIn ? config.MpdInAppName : config.MpdOutAppName;
            var formulaAppName = useMpdIn ? config.MpdInFormulaAppName : config.MpdOutFormulaAppName;

            var gate = GetGate(workPos);
            await gate.WaitAsync(token);
            Result<ushort[]> readResult;
            try
            {
                readResult = DutReadWriteCore(dev, slot, ch,
                    appName, operation: 0, dataIn: null, dataOutCount: dataOutCount);
            }
            finally
            {
                gate.Release();
            }
            var ok = readResult.IsSuccess && readResult.Data.Length >= chCount * 2;

            var values = new double[chCount];
            for (int i = 0; i < chCount; i++)
            {
                token.ThrowIfCancellationRequested();
                double value = 0;
                if (ok)
                {
                    double adc = CombineHighLow(readResult.Data[i * 2], readResult.Data[i * 2 + 1]);
                    var calc = await FormularCalcAsync(formulaAppName, [adc]);
                    if (calc.IsSuccess) value = calc.Data;
                }
                values[i] = value;
            }

            return Result<double[]>.Success(values);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "实时读取 MPD 异常");
            return Result<double[]>.Fail(ex.Message, ex);
        }
    }

    // ====================================================================
    // 后台轮询
    // ====================================================================

    public Task StartMonitoring(WorkPos workPos)
    {
        if (workPos.HasFlag(WorkPos.Left))
            StartMonitoringLeft();
        if (workPos.HasFlag(WorkPos.Right))
            StartMonitoringRight();
        return Task.CompletedTask;
    }

    private void StartMonitoringLeft()
    {
        if (IsMonitoringLeft) return;
        var cts = new CancellationTokenSource();
        _ctsLeft = cts;
        IsMonitoringLeft = true;
        // 不保留轮询任务的引用：StopMonitoring 不会阻塞等待它退出（见其注释）
        _ = Task.Run(() => PollLoopAsync(WorkPos.Left, cts.Token), cts.Token);
    }

    private void StartMonitoringRight()
    {
        if (IsMonitoringRight) return;
        var cts = new CancellationTokenSource();
        _ctsRight = cts;
        IsMonitoringRight = true;
        _ = Task.Run(() => PollLoopAsync(WorkPos.Right, cts.Token), cts.Token);
    }

    private async Task PollLoopAsync(WorkPos workPos, CancellationToken ct)
    {
        var config = await _configService.LoadAsync<IspBoardConfig>();
        var interval = TimeSpan.FromMilliseconds(config?.RspPollingIntervalMs ?? 200);
        _logger.Information("ISP Board {pos} 后台轮询已启动，间隔 {interval}ms", workPos, interval.TotalMilliseconds);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var (rspData, mpdData, ipsnData) = await PollStationAsync(workPos, ct);
                if (rspData.Length > 0)
                    RspDataUpdated?.Invoke(this, rspData);
                if (mpdData.Length > 0)
                    MpdDataUpdated?.Invoke(this, mpdData);
                IpsnDataUpdated?.Invoke(this, ipsnData);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "ISP Board {pos} 轮询异常", workPos);
            }

            try
            {
                await Task.Delay(interval, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _logger.Information("ISP Board {pos} 后台轮询已停止", workPos);
    }

    /// <summary>
    /// 停止指定工位的后台轮询：只发取消信号后立即返回，不等待轮询任务退出。
    /// 轮询线程会向 UI 线程同步派发事件（订阅者用 Execute.OnUIThread → Dispatcher.Invoke），
    /// 而调用方（节点/对话框）就在 UI 线程上；若在此阻塞等待轮询退出，两者会互等造成死锁。
    /// 硬件互斥由该工位的闸保证，残余的当前轮读取会在闸内串行完成。
    /// </summary>
    public void StopMonitoring(WorkPos workPos)
    {
        if (workPos.HasFlag(WorkPos.Left))
            StopMonitoringLeft();
        if (workPos.HasFlag(WorkPos.Right))
            StopMonitoringRight();
    }

    private void StopMonitoringLeft()
    {
        if (!IsMonitoringLeft) return;

        var cts = _ctsLeft;
        _ctsLeft = null;
        IsMonitoringLeft = false;

        // 已 Cancel 的 token 在 Dispose 后仍可正确报告取消状态（ThrowIfCancellationRequested / Task.Delay 均安全）
        cts?.Cancel();
        cts?.Dispose();

        _logger.Information("ISP Board 左工位后台轮询已停止");
    }

    private void StopMonitoringRight()
    {
        if (!IsMonitoringRight) return;

        var cts = _ctsRight;
        _ctsRight = null;
        IsMonitoringRight = false;

        cts?.Cancel();
        cts?.Dispose();

        _logger.Information("ISP Board 右工位后台轮询已停止");
    }

    /// <summary>
    /// 执行单个工位的一次轮询：复用该工位的实时读取方法（ReadRspAsync / ReadMpdInAsync / ReadMpdOutAsync / ReadIpsnAsync）。
    /// 单个读取失败时降级为空数据，不影响本轮其余结果。
    /// </summary>
    private async Task<(RspData[] Rsp, MpdData[] Mpd, IpsnData Ipsn)> PollStationAsync(WorkPos workPos, CancellationToken ct)
    {
        var rsp = ReadRspAsync(workPos, ct);
        var mpdIn = ReadMpdInAsync(workPos, ct);
        var mpdOut = ReadMpdOutAsync(workPos, ct);
        var ipsn = ReadIpsnAsync(workPos, ct);

        await Task.WhenAll(rsp, mpdIn, mpdOut, ipsn);

        return (
            rsp.Result.IsSuccess && rsp.Result.Data != null ? rsp.Result.Data : [],
            ZipMpd(workPos, mpdIn.Result, mpdOut.Result),
            ToIpsnData(workPos, ipsn.Result));
    }

    /// <summary>IPSN 读取结果转 IpsnData；失败时为空字符串。</summary>
    private static IpsnData ToIpsnData(WorkPos workPos, Result<string> result)
        => new(workPos, result.IsSuccess && result.Data != null ? result.Data : "");

    /// <summary>将 MPD_IN / MPD_OUT 两路读数合并为 MpdData；失败的一路对应通道补 0。</summary>
    private static MpdData[] ZipMpd(WorkPos workPos, Result<double[]> mpdIn, Result<double[]> mpdOut)
    {
        var ins = mpdIn.IsSuccess && mpdIn.Data != null ? mpdIn.Data : [];
        var outs = mpdOut.IsSuccess && mpdOut.Data != null ? mpdOut.Data : [];
        int count = Math.Max(ins.Length, outs.Length);
        var arr = new MpdData[count];
        for (int i = 0; i < count; i++)
            arr[i] = new MpdData(workPos, i, i < ins.Length ? ins[i] : 0, i < outs.Length ? outs[i] : 0);
        return arr;
    }

    /// <summary>
    /// 从差损（跳线偏移）配置中取出所有标记为「光源」的通道，按槽位/通道排序，
    /// 并根据其绑定光开关组的当前口子选择跳线1/跳线2 的实际功率，组成 RSP 光源值数组。
    /// </summary>
    private async Task<double[]> ResolveChannelLightAsync(WorkPos workPos, IReadOnlyDictionary<int, int> switchStatus)
    {
        var configType = workPos == WorkPos.Left
            ? typeof(JumperOffsetConfigLeft)
            : typeof(JumperOffsetConfigRight);

        JumperOffsetConfig? config;
        try
        {
            config = await _configService.LoadAsync(configType) as JumperOffsetConfig;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "读取差损配置失败({WorkPos})", workPos);
            return [];
        }

        if (config?.Slots is not { Count: > 0 })
            return [];

        var lightChannels = config.Slots
            .Where(s => s.SlotType == OpticalChannelType.LightSource)
            .OrderBy(s => s.SlotNumber)
            .SelectMany(s => (s.Channels ?? []).OrderBy(c => c.ChannelNumber))
            .ToList();

        var values = new double[lightChannels.Count];
        for (int i = 0; i < lightChannels.Count; i++)
        {
            var ch = lightChannels[i];
            bool useJumper2 = ch.OpticalSwitchGroup is >= 1 and <= 16
                && switchStatus.TryGetValue(ch.OpticalSwitchGroup, out var pos)
                && pos == 1;
            values[i] = useJumper2 ? ch.Jumper2Power : ch.Jumper1Power;
        }

        return values;
    }

    /// <summary>合并高低字节为一个 16 位无符号值</summary>
    private static double CombineHighLow(ushort high, ushort low)
        => ((byte)(high & 0xFF) << 8) | (byte)(low & 0xFF);

    public void Dispose()
    {
        StopMonitoring(WorkPos.Left | WorkPos.Right);
        _hwGateLeft.Dispose();
        _hwGateRight.Dispose();
        _formulaGate.Dispose();
        GC.SuppressFinalize(this);
    }
}

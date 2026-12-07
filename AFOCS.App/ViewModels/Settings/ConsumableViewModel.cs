using System.Threading.Tasks;
using AFOCS.App.Models;
using AFOCS.Infrastructure;
using Caliburn.Micro;

namespace AFOCS.App.ViewModels.Settings;

/// <summary>
/// 耗材设置表单视图模型：编辑即实时保存耗材配置，并提供次数清零操作。
/// 序列号不符合「通用」格式（首字母 + 长度）时对应输入框显示红色，但不阻止保存。
/// <see cref="CanConfigureAdvanced"/> 为 false 时（工位总览弹窗），最大次数与 SN 格式只读。
/// </summary>
public class ConsumableViewModel : PropertyChangedBase
{
    private readonly IConfigService _configService;
    private readonly ConsumableConfig _config;

    /// <summary>是否允许配置最大次数与 SN 格式（工位总览弹窗中为 false，只读）</summary>
    public bool CanConfigureAdvanced { get; }

    public ConsumableViewModel(IConfigService configService, bool canConfigureAdvanced)
    {
        _configService = configService;
        CanConfigureAdvanced = canConfigureAdvanced;
        _config = Task.Run(() => configService.LoadAsync<ConsumableConfig>()).GetAwaiter().GetResult()
                  ?? new ConsumableConfig();
    }

    // ========== 左工位：加电座 ==========

    public string LeftSocketSerialNumber
    {
        get => _config.Left.SocketSerialNumber;
        set
        {
            if (_config.Left.SocketSerialNumber == value) return;
            _config.Left.SocketSerialNumber = value;
            NotifyOfPropertyChange(nameof(LeftSocketSerialNumber));
            NotifyOfPropertyChange(nameof(LeftSocketSerialNumberValid));
            Persist();
        }
    }

    public bool LeftSocketSerialNumberValid => IsSnValid(LeftSocketSerialNumber, SocketSnPrefix, SocketSnLength);

    public int LeftSocketPowerOnCount
    {
        get => _config.Left.SocketPowerOnCount;
        set
        {
            if (_config.Left.SocketPowerOnCount == value) return;
            _config.Left.SocketPowerOnCount = value;
            NotifyOfPropertyChange(nameof(LeftSocketPowerOnCount));
            Persist();
        }
    }

    public int LeftSocketMaxPowerOnCount
    {
        get => _config.Left.SocketMaxPowerOnCount;
        set
        {
            if (_config.Left.SocketMaxPowerOnCount == value) return;
            _config.Left.SocketMaxPowerOnCount = value;
            NotifyOfPropertyChange(nameof(LeftSocketMaxPowerOnCount));
            Persist();
        }
    }

    // ========== 左工位：光纤1（跳线1） ==========

    public string LeftFiber1SerialNumber
    {
        get => _config.Left.Fiber1SerialNumber;
        set
        {
            if (_config.Left.Fiber1SerialNumber == value) return;
            _config.Left.Fiber1SerialNumber = value;
            NotifyOfPropertyChange(nameof(LeftFiber1SerialNumber));
            NotifyOfPropertyChange(nameof(LeftFiber1SerialNumberValid));
            Persist();
        }
    }

    public bool LeftFiber1SerialNumberValid => IsSnValid(LeftFiber1SerialNumber, FiberSnPrefix, FiberSnLength);

    public int LeftFiber1InsertCount
    {
        get => _config.Left.Fiber1InsertCount;
        set
        {
            if (_config.Left.Fiber1InsertCount == value) return;
            _config.Left.Fiber1InsertCount = value;
            NotifyOfPropertyChange(nameof(LeftFiber1InsertCount));
            Persist();
        }
    }

    public int LeftFiber1MaxInsertCount
    {
        get => _config.Left.Fiber1MaxInsertCount;
        set
        {
            if (_config.Left.Fiber1MaxInsertCount == value) return;
            _config.Left.Fiber1MaxInsertCount = value;
            NotifyOfPropertyChange(nameof(LeftFiber1MaxInsertCount));
            Persist();
        }
    }

    // ========== 左工位：光纤2（跳线2） ==========

    public string LeftFiber2SerialNumber
    {
        get => _config.Left.Fiber2SerialNumber;
        set
        {
            if (_config.Left.Fiber2SerialNumber == value) return;
            _config.Left.Fiber2SerialNumber = value;
            NotifyOfPropertyChange(nameof(LeftFiber2SerialNumber));
            NotifyOfPropertyChange(nameof(LeftFiber2SerialNumberValid));
            Persist();
        }
    }

    public bool LeftFiber2SerialNumberValid => IsSnValid(LeftFiber2SerialNumber, FiberSnPrefix, FiberSnLength);

    public int LeftFiber2InsertCount
    {
        get => _config.Left.Fiber2InsertCount;
        set
        {
            if (_config.Left.Fiber2InsertCount == value) return;
            _config.Left.Fiber2InsertCount = value;
            NotifyOfPropertyChange(nameof(LeftFiber2InsertCount));
            Persist();
        }
    }

    public int LeftFiber2MaxInsertCount
    {
        get => _config.Left.Fiber2MaxInsertCount;
        set
        {
            if (_config.Left.Fiber2MaxInsertCount == value) return;
            _config.Left.Fiber2MaxInsertCount = value;
            NotifyOfPropertyChange(nameof(LeftFiber2MaxInsertCount));
            Persist();
        }
    }

    // ========== 右工位：加电座 ==========

    public string RightSocketSerialNumber
    {
        get => _config.Right.SocketSerialNumber;
        set
        {
            if (_config.Right.SocketSerialNumber == value) return;
            _config.Right.SocketSerialNumber = value;
            NotifyOfPropertyChange(nameof(RightSocketSerialNumber));
            NotifyOfPropertyChange(nameof(RightSocketSerialNumberValid));
            Persist();
        }
    }

    public bool RightSocketSerialNumberValid => IsSnValid(RightSocketSerialNumber, SocketSnPrefix, SocketSnLength);

    public int RightSocketPowerOnCount
    {
        get => _config.Right.SocketPowerOnCount;
        set
        {
            if (_config.Right.SocketPowerOnCount == value) return;
            _config.Right.SocketPowerOnCount = value;
            NotifyOfPropertyChange(nameof(RightSocketPowerOnCount));
            Persist();
        }
    }

    public int RightSocketMaxPowerOnCount
    {
        get => _config.Right.SocketMaxPowerOnCount;
        set
        {
            if (_config.Right.SocketMaxPowerOnCount == value) return;
            _config.Right.SocketMaxPowerOnCount = value;
            NotifyOfPropertyChange(nameof(RightSocketMaxPowerOnCount));
            Persist();
        }
    }

    // ========== 右工位：光纤1（跳线1） ==========

    public string RightFiber1SerialNumber
    {
        get => _config.Right.Fiber1SerialNumber;
        set
        {
            if (_config.Right.Fiber1SerialNumber == value) return;
            _config.Right.Fiber1SerialNumber = value;
            NotifyOfPropertyChange(nameof(RightFiber1SerialNumber));
            NotifyOfPropertyChange(nameof(RightFiber1SerialNumberValid));
            Persist();
        }
    }

    public bool RightFiber1SerialNumberValid => IsSnValid(RightFiber1SerialNumber, FiberSnPrefix, FiberSnLength);

    public int RightFiber1InsertCount
    {
        get => _config.Right.Fiber1InsertCount;
        set
        {
            if (_config.Right.Fiber1InsertCount == value) return;
            _config.Right.Fiber1InsertCount = value;
            NotifyOfPropertyChange(nameof(RightFiber1InsertCount));
            Persist();
        }
    }

    public int RightFiber1MaxInsertCount
    {
        get => _config.Right.Fiber1MaxInsertCount;
        set
        {
            if (_config.Right.Fiber1MaxInsertCount == value) return;
            _config.Right.Fiber1MaxInsertCount = value;
            NotifyOfPropertyChange(nameof(RightFiber1MaxInsertCount));
            Persist();
        }
    }

    // ========== 右工位：光纤2（跳线2） ==========

    public string RightFiber2SerialNumber
    {
        get => _config.Right.Fiber2SerialNumber;
        set
        {
            if (_config.Right.Fiber2SerialNumber == value) return;
            _config.Right.Fiber2SerialNumber = value;
            NotifyOfPropertyChange(nameof(RightFiber2SerialNumber));
            NotifyOfPropertyChange(nameof(RightFiber2SerialNumberValid));
            Persist();
        }
    }

    public bool RightFiber2SerialNumberValid => IsSnValid(RightFiber2SerialNumber, FiberSnPrefix, FiberSnLength);

    public int RightFiber2InsertCount
    {
        get => _config.Right.Fiber2InsertCount;
        set
        {
            if (_config.Right.Fiber2InsertCount == value) return;
            _config.Right.Fiber2InsertCount = value;
            NotifyOfPropertyChange(nameof(RightFiber2InsertCount));
            Persist();
        }
    }

    public int RightFiber2MaxInsertCount
    {
        get => _config.Right.Fiber2MaxInsertCount;
        set
        {
            if (_config.Right.Fiber2MaxInsertCount == value) return;
            _config.Right.Fiber2MaxInsertCount = value;
            NotifyOfPropertyChange(nameof(RightFiber2MaxInsertCount));
            Persist();
        }
    }

    // ========== 通用：SN 格式 ==========

    public string FiberSnPrefix
    {
        get => _config.Format.FiberSnPrefix;
        set
        {
            if (_config.Format.FiberSnPrefix == value) return;
            _config.Format.FiberSnPrefix = value;
            NotifyOfPropertyChange(nameof(FiberSnPrefix));
            NotifySnValidations();
            Persist();
        }
    }

    public int FiberSnLength
    {
        get => _config.Format.FiberSnLength;
        set
        {
            if (_config.Format.FiberSnLength == value) return;
            _config.Format.FiberSnLength = value;
            NotifyOfPropertyChange(nameof(FiberSnLength));
            NotifySnValidations();
            Persist();
        }
    }

    public string SocketSnPrefix
    {
        get => _config.Format.SocketSnPrefix;
        set
        {
            if (_config.Format.SocketSnPrefix == value) return;
            _config.Format.SocketSnPrefix = value;
            NotifyOfPropertyChange(nameof(SocketSnPrefix));
            NotifySnValidations();
            Persist();
        }
    }

    public int SocketSnLength
    {
        get => _config.Format.SocketSnLength;
        set
        {
            if (_config.Format.SocketSnLength == value) return;
            _config.Format.SocketSnLength = value;
            NotifyOfPropertyChange(nameof(SocketSnLength));
            NotifySnValidations();
            Persist();
        }
    }

    // ========== 操作 ==========

    public void ResetLeftSocketCount() => LeftSocketPowerOnCount = 0;

    public void ResetLeftFiber1Count() => LeftFiber1InsertCount = 0;

    public void ResetLeftFiber2Count() => LeftFiber2InsertCount = 0;

    public void ResetRightSocketCount() => RightSocketPowerOnCount = 0;

    public void ResetRightFiber1Count() => RightFiber1InsertCount = 0;

    public void ResetRightFiber2Count() => RightFiber2InsertCount = 0;

    /// <summary>直接保存（不做校验，供设置页框架在关闭 / 应用时调用）。</summary>
    public Task Save() => _configService.SaveAsync(_config);

    /// <summary>序列号是否满足「通用」格式（首字母 + 长度）；空序列号视为尚未填写，不标红。</summary>
    private static bool IsSnValid(string sn, string prefix, int length)
        => string.IsNullOrWhiteSpace(sn)
           || (sn.Length == length && sn.StartsWith(prefix ?? string.Empty, StringComparison.OrdinalIgnoreCase));

    private void Persist() => _ = _configService.SaveAsync(_config);

    private void NotifySnValidations()
    {
        NotifyOfPropertyChange(nameof(LeftSocketSerialNumberValid));
        NotifyOfPropertyChange(nameof(LeftFiber1SerialNumberValid));
        NotifyOfPropertyChange(nameof(LeftFiber2SerialNumberValid));
        NotifyOfPropertyChange(nameof(RightSocketSerialNumberValid));
        NotifyOfPropertyChange(nameof(RightFiber1SerialNumberValid));
        NotifyOfPropertyChange(nameof(RightFiber2SerialNumberValid));
    }
}

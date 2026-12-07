using AFOCS.Infrastructure;

namespace AFOCS.Devices.OpticalPowerMeters;

public interface IOpticalPowerMeter: IDevice
{
    OpticalPowerMeterConfig GetConfig();
    Task SaveConfigAsync(OpticalPowerMeterConfig config);

    JumperOffsetConfig GetJumperConfig();
    Task SaveJumperConfigAsync(JumperOffsetConfig config);

    #region 轮询

    /// <summary>轮询数据更新事件（每次轮询完成后，携带本轮读到的功率计通道值）</summary>
    event EventHandler<OpticalPowerDataChangedEventArgs>? DataChanged;

    /// <summary>启动后台轮询；轮询间隔取配置中的 PollIntervalMs</summary>
    Task StartMonitoring();

    void StopMonitoring();

    bool IsMonitoring { get; }

    #endregion

    #region 光源相关

    Task<Result<bool>> GetOsReadyAsync(int slot);


    Task<Result<bool>> GetOsStatusAsync(int slot, int channel);

    // 光源开关：value 1=打开，0=关闭
    Task<Result> SetOsStatusAsync(int slot, int channel, int value);

    // power:mw
    Task<Result> SetOsPowerAsync(int slot,int channel,double power);

    Task<Result<double>> GetOsPowerAsync(int slot, int channel);
    Task<Result<double[]>> GetOsPowerAsync(int slot);

    // dac
    Task<Result> SetOsDacAsync(int slot, int channel, int dac);

    Task<Result<int>> GetOsDacAsync(int slot, int channel);

    #endregion


    #region 功率计相关

    Task<Result<bool>> GetOpmReadyAsync(int slot);

    // dbm
    Task<Result<double>> GetOpmPowerAsync(int slot, int channel);
    Task<Result<double[]>> GetOpmPowerAsync(int slot);

    //dbm
    Task<Result> SetOpmOffsetAsync(int slot,int channel,double offset);

    Task<Result<double>> GetOpmOffsetAsync(int slot, int channel);



    #endregion
}
using System.ComponentModel;
using System.ComponentModel.Composition;
using AFOCS.Communication;
using AFOCS.Infrastructure;
using Serilog;

namespace AFOCS.Devices.OpticalPowerMeters;

[Export]
[Export(typeof(IOpticalPowerMeter))]
[Description("左工位功率计")]
[method: ImportingConstructor]
public class OpticalPowerMeterLeft(
    ITcpClient tcpClient,
    IConfigService configService,
    ILogger logger)
    : OpticalPowerMeter<OpticalPowerMeterConfigLeft>(tcpClient, configService, logger)
{
    public override WorkPos WorkPos => WorkPos.Left;
    protected override Type JumperConfigType => typeof(JumperOffsetConfigLeft);
}


[Export]
[Export(typeof(IOpticalPowerMeter))]
[Description("右工位功率计")]
[method: ImportingConstructor]
public class OpticalPowerMeterRight(
    ITcpClient tcpClient,
    IConfigService configService,
    ILogger logger)
    : OpticalPowerMeter<OpticalPowerMeterConfigRight>(tcpClient, configService, logger)
{
    public override WorkPos WorkPos => WorkPos.Right;
    protected override Type JumperConfigType => typeof(JumperOffsetConfigRight);
}

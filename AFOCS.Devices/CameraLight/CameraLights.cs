using System.ComponentModel;
using System.ComponentModel.Composition;
using AFOCS.Communication;
using AFOCS.Infrastructure;
using Serilog;

namespace AFOCS.Devices.CameraLight;

/// <summary>5V 光源控制器（串口）。</summary>
[Export(typeof(ICameraLight5V))]
[Description("5V光源")]
public class CameraLight5V : CameraLightBase<CameraLight5VConfig>, ICameraLight5V
{
    [method: ImportingConstructor]
    public CameraLight5V(ISerialPortClient serialPortClient, IConfigService configService, ILogger logger)
        : base(serialPortClient, configService, logger)
    {
    }
}

/// <summary>24V 光源控制器（串口）。</summary>
[Export(typeof(ICameraLight24V))]
[Description("24V光源")]
public class CameraLight24V : CameraLightBase<CameraLight24VConfig>, ICameraLight24V
{
    [method: ImportingConstructor]
    public CameraLight24V(ISerialPortClient serialPortClient, IConfigService configService, ILogger logger)
        : base(serialPortClient, configService, logger)
    {
    }
}

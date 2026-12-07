using System.ComponentModel;
using System.ComponentModel.Composition;
using AFOCS.Infrastructure;
using Serilog;

namespace AFOCS.Devices.Camera;


[Export]
[Export(typeof(ICamera))]
[Description("左上相机")]
[method: ImportingConstructor]
public class CameraLeftUp(IConfigService configService, ILogger logger)
    : Camera<CameraConfigLeftUp>(configService, logger)
{
    public override WorkPos WorkPos => WorkPos.Left;
}



[Export]
[Export(typeof(ICamera))]
[Description("左下相机")]
[method: ImportingConstructor]
public class CameraLeftDown(IConfigService configService, ILogger logger)
    : Camera<CameraConfigLeftDown>(configService, logger)
{
    public override WorkPos WorkPos => WorkPos.Left;
}


[Export]
[Export(typeof(ICamera))]
[Description("右下相机")]
[method: ImportingConstructor]
public class CameraRightDown(IConfigService configService, ILogger logger)
    : Camera<CameraConfigRightDown>(configService, logger)
{
    public override WorkPos WorkPos => WorkPos.Right;
}


[Export]
[Export(typeof(ICamera))]
[Description("右上相机")]
[method: ImportingConstructor]
public class CameraRightUp(IConfigService configService, ILogger logger)
    : Camera<CameraConfigRightUp>(configService, logger)
{
    public override WorkPos WorkPos => WorkPos.Right;
}
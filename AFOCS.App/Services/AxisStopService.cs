using System.ComponentModel.Composition;
using AFOCS.Devices.AkribrisMotion;
using AFOCS.Devices.BusAxisDevice;
using AFOCS.Infrastructure;

namespace AFOCS.App.Services;

/// <summary>
/// 轴停止服务实现：停止指定工位的所有轴。
/// EtherCAT 总线轴左工位为 0-9、右工位为 10-19；雅克贝斯直连轴按实例所属工位停止全部轴。
/// </summary>
[Export(typeof(IAxisStopService))]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class AxisStopService : IAxisStopService
{
    private readonly IBusAxisDevice _busAxisDevice;
    private readonly IReadOnlyList<IAkribisMotion> _akribisMotions;

    [ImportingConstructor]
    public AxisStopService(IBusAxisDevice busAxisDevice, [ImportMany] IEnumerable<IAkribisMotion> akribisMotions)
    {
        _busAxisDevice = busAxisDevice;
        _akribisMotions = akribisMotions as IReadOnlyList<IAkribisMotion> ?? akribisMotions.ToList();
    }

    public async Task StopAllAxesAsync(WorkPos workPos, bool emergency)
    {
        var tasks = new List<Task>();

        // 1. EtherCAT 总线轴：左工位 0-9，右工位 10-19
        var start = workPos == WorkPos.Left ? 0 : 10;
        for (var i = 0; i < 10; i++)
            tasks.Add(_busAxisDevice.StopAxisAsync((BusAxisId)(start + i), emergency));

        // 2. 雅克贝斯直连轴：当前工位的所有实例（每实例含 X/Y/Z 三轴）。
        //    使用 Abort（立即中止）而非 Stop（减速停止），确保取消 / 报警时轴立即停止，不再滑行。
        foreach (var motion in _akribisMotions.Where(m => m.WorkPos == workPos))
            tasks.Add(motion.EmergencyStopAllAsync());

        await Task.WhenAll(tasks);
    }
}

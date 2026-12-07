using System.ComponentModel;
using System.ComponentModel.Composition;
using AFOCS.Devices.Camera;
using AFOCS.FlowNodeEditor.Models;
using AFOCS.FlowNodeEditor.Services;
using AFOCS.Infrastructure;
using AFOCS.Infrastructure.Extensions;
using AFOCS.VisionEditor.Models;
using Serilog;
using Xceed.Wpf.Toolkit.PropertyGrid.Attributes;

using AFOCS.Framework.Modules.Toolbox;
using AFOCS.FlowNodeEditor.ViewModels;
using System.Text.Json.Serialization;

namespace AFOCS.App.Nodes.Vision;

/// <summary>
/// 相机采集节点：从指定相机获取一帧灰度图，输出 PixelData 给下游视觉检测节点。
/// </summary>
[Export]
[Export(typeof(INodeDefinition))]
[PartCreationPolicy(CreationPolicy.NonShared)]
[NodeDefinition("App.CameraCapture", "相机采集", "视觉")]
[AFOCS.Framework.Modules.Toolbox.ToolboxItem(typeof(NodeEditorDocumentViewModel), "相机采集", "视觉")]
[CategoryOrder("基础", 0), 
 CategoryOrder("配置", 1),
 CategoryOrder("输入", 2), 
 CategoryOrder("输出", 3)]
public class CameraCaptureNodeDefinition : NodeDefinitionBase, IExecutableNode
{
    private readonly Dictionary<string, ICamera> _cameraMap;

    [ImportingConstructor]
    public CameraCaptureNodeDefinition([ImportMany] IEnumerable<ICamera> cameras)
    {
        CameraNameRegistry.Register(cameras);
        _cameraMap = cameras.ToDictionary(c => c.GetType().GetDescription());
    }

    // ========== 输出端口 ==========
    [JsonIgnore]
    [Browsable(false)]
    [NodePort("Image", "图像", NodePortType.Object, false)]
    [Category("输出")]
    public PixelData? Image { get; set; }

    // ========== 配置属性 ==========

    [DisplayName("相机")]
    [ItemsSource(typeof(CameraItemsSource))]
    [Category("配置")]
    public string CameraName
    {
        get;
        set => Set(ref field, value);
    } = string.Empty;

    // ========== 执行 ==========

    public async Task<Dictionary<string, object?>> ExecuteAsync(Dictionary<string, object?> context)
    {
        if (string.IsNullOrWhiteSpace(CameraName))
            throw new InvalidOperationException("相机采集节点：未选择相机");
        if (!_cameraMap.TryGetValue(CameraName, out var camera))
            throw new InvalidOperationException($"相机采集节点：未找到相机 \"{CameraName}\"，可用：{string.Join(", ", _cameraMap.Keys)}");

        var result = await camera.GrabFrameAsync();
        if (!result.IsSuccess)
            throw new InvalidOperationException($"相机采集节点：{CameraName} 采集失败 - {result.Message}");

        var (data, w, h, isMono) = result.Data;

        byte[] pixelData;
        int channels;
        if (isMono)
        {
            pixelData = data;
            channels = 1;
        }
        else
        {
            // 彩色相机：BGR → 灰度（简单平均）
            channels = 1;
            int totalPixels = w * h;
            pixelData = new byte[totalPixels];
            for (int i = 0; i < totalPixels; i++)
            {
                int srcIdx = i * 3;
                byte b = data[srcIdx];
                byte g = data[srcIdx + 1];
                byte r = data[srcIdx + 2];
                pixelData[i] = (byte)((r * 76 + g * 150 + b * 30) >> 8); // 加权灰度
            }
        }

        Image = new PixelData(pixelData, w, h, channels);

        // 把相机名写入共享上下文，供下游视觉检测节点发布绘制消息时自动关联相机
        context["CameraName"] = CameraName;

        return new Dictionary<string, object?> { ["Image"] = Image };
    }

    public class CameraItemsSource : IItemsSource
    {
        public ItemCollection GetValues()
        {
            var items = new ItemCollection();

            // 只列出当前工位的相机（左右工位各有一上一侧共两台）
            foreach (var name in CameraNameRegistry.NamesForStation(NodeEditContext.Station))
                items.Add(name, name);
            return items;
        }
    }
}

/// <summary>
/// 共享相机名称注册表：相机节点实例化时填充，供 PropertyGrid ItemsSource（无参构造）与
/// 视觉检测节点跨节点共享相机列表。
/// 同时记录每台相机所属工位，供属性面板下拉按工位过滤。
/// </summary>
public static class CameraNameRegistry
{
    /// <summary>相机名称与其所属工位</summary>
    public readonly record struct Entry(string Name, WorkPos WorkPos);

    private static readonly List<Entry> _entries = [];

    public static IReadOnlyList<Entry> Entries
    {
        get { lock (_entries) return _entries.ToList(); }
    }

    public static IReadOnlyList<string> Names
    {
        get { lock (_entries) return _entries.Select(e => e.Name).ToList(); }
    }

    /// <summary>取指定工位可用的相机名称（<c>Left | Right</c> 表示通用，任何工位都可用）</summary>
    public static IReadOnlyList<string> NamesForStation(WorkPos station)
    {
        lock (_entries)
            return _entries
                .Where(e => e.WorkPos.HasFlag(station))
                .Select(e => e.Name)
                .ToList();
    }

    public static void Register(IEnumerable<ICamera> cameras)
    {
        var entries = cameras
            .Select(c => new Entry(c.GetType().GetDescription(), c.WorkPos))
            .ToList();

        lock (_entries)
        {
            _entries.Clear();
            _entries.AddRange(entries);
        }
    }
}

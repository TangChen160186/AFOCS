using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using AFOCS.FlowNodeEditor.Services;
using Caliburn.Micro;

namespace AFOCS.FlowNodeEditor.Models;

public static class NodeDefinitionHelper
{
    // ========== 反射结果缓存 ==========
    // 节点定义的类型信息（特性、端口、属性）只与「类型」有关，与实例无关。
    // 打开包含大量节点的流程文件时，每个节点都会查询一次这些反射结果，
    // 未缓存时开销随节点数线性增长（数百个节点可达数十万次反射调用），这里按类型缓存。
    private static readonly ConcurrentDictionary<Type, NodeDefinitionAttribute?> AttributeCache = new();
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<INodePortDefinition>> InputPortsCache = new();
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<INodePortDefinition>> OutputPortsCache = new();
    private static readonly ConcurrentDictionary<Type, Dictionary<string, PropertyInfo>> PropertiesCache = new();

    private static Dictionary<string, PropertyInfo> GetPropertiesMap(Type type)
        => PropertiesCache.GetOrAdd(type, static t =>
        {
            var map = new Dictionary<string, PropertyInfo>(StringComparer.Ordinal);
            foreach (var prop in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                // 子类用 new 隐藏基类同名属性时会出现重复，保留第一个即可
                if (prop.GetIndexParameters().Length == 0 && !map.ContainsKey(prop.Name))
                    map[prop.Name] = prop;
            }
            return map;
        });

    public static NodeDefinitionAttribute? GetDefinitionAttribute(INodeDefinition definition)
        => AttributeCache.GetOrAdd(definition.GetType(),
            static t => t.GetCustomAttribute<NodeDefinitionAttribute>());

    /// <summary>读取定义上的属性值（走缓存，避免每次 GetProperty 的反射查找）</summary>
    public static object? GetPropertyValue(INodeDefinition definition, string propertyName)
        => GetPropertiesMap(definition.GetType()).TryGetValue(propertyName, out var prop)
            ? prop.GetValue(definition)
            : null;

    public static string GetTypeId(INodeDefinition definition)
    {
        var attr = GetDefinitionAttribute(definition);
        return attr?.TypeId ?? definition.GetType().FullName ?? definition.GetType().Name;
    }

    public static string GetDisplayName(INodeDefinition definition)
    {
        var attr = GetDefinitionAttribute(definition);
        return attr?.DisplayName ?? definition.GetType().Name;
    }

    public static string GetCategory(INodeDefinition definition)
    {
        var attr = GetDefinitionAttribute(definition);
        return attr?.Category ?? "未分类";
    }

    public static Uri? GetIconSource(INodeDefinition definition)
    {
        var attr = GetDefinitionAttribute(definition);
        return attr?.IconSource != null ? new Uri(attr.IconSource) : null;
    }

    public static bool HasExecutionInput(INodeDefinition definition)
    {
        var attr = GetDefinitionAttribute(definition);
        return attr?.HasExecutionInput ?? typeof(IExecutableNode).IsAssignableFrom(definition.GetType());
    }

    public static bool HasExecutionOutput(INodeDefinition definition)
    {
        var attr = GetDefinitionAttribute(definition);
        return attr?.HasExecutionOutput ?? typeof(IExecutableNode).IsAssignableFrom(definition.GetType());
    }

    public static bool HasExecutionFlow(INodeDefinition definition)
    {
        return HasExecutionInput(definition) || HasExecutionOutput(definition);
    }

    public static IReadOnlyList<INodePortDefinition> GetInputPorts(INodeDefinition definition)
        => InputPortsCache.GetOrAdd(definition.GetType(), static type =>
        {
            var ports = new List<INodePortDefinition>();

            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var portAttr = prop.GetCustomAttribute<NodePortAttribute>();
                if (portAttr != null && portAttr.IsInput)
                {
                    ports.Add(new RuntimePortDefinition(portAttr.Name, portAttr.DisplayName, portAttr.PortType));
                }
            }

            if (HasExecutionInputCore(type))
            {
                ports.Add(new RuntimePortDefinition("In", "输入", NodePortType.Execution));
            }

            return ports;
        });

    public static IReadOnlyList<INodePortDefinition> GetOutputPorts(INodeDefinition definition)
        => OutputPortsCache.GetOrAdd(definition.GetType(), static type =>
        {
            var ports = new List<INodePortDefinition>();

            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var portAttr = prop.GetCustomAttribute<NodePortAttribute>();
                if (portAttr != null && !portAttr.IsInput)
                {
                    ports.Add(new RuntimePortDefinition(portAttr.Name, portAttr.DisplayName, portAttr.PortType));
                }
            }

            if (HasExecutionOutputCore(type))
            {
                ports.Add(new RuntimePortDefinition("Out", "输出", NodePortType.Execution));
            }

            return ports;
        });

    private static bool HasExecutionInputCore(Type type)
        => GetCachedAttribute(type)?.HasExecutionInput ?? typeof(IExecutableNode).IsAssignableFrom(type);

    private static bool HasExecutionOutputCore(Type type)
        => GetCachedAttribute(type)?.HasExecutionOutput ?? typeof(IExecutableNode).IsAssignableFrom(type);

    private static NodeDefinitionAttribute? GetCachedAttribute(Type type)
        => AttributeCache.GetOrAdd(type, static t => t.GetCustomAttribute<NodeDefinitionAttribute>());

    public static bool IsInputPortProperty(INodeDefinition definition, string propertyName)
    {
        if (!GetPropertiesMap(definition.GetType()).TryGetValue(propertyName, out var prop)) return false;
        var portAttr = prop.GetCustomAttribute<NodePortAttribute>();
        return portAttr != null && portAttr.IsInput;
    }

    public static bool IsOutputPortProperty(INodeDefinition definition, string propertyName)
    {
        if (!GetPropertiesMap(definition.GetType()).TryGetValue(propertyName, out var prop)) return false;
        var portAttr = prop.GetCustomAttribute<NodePortAttribute>();
        return portAttr != null && !portAttr.IsInput;
    }

    public static bool AllowPropertyEdit(INodeDefinition definition, string propertyName)
    {
        if (!GetPropertiesMap(definition.GetType()).TryGetValue(propertyName, out var prop)) return true;
        var portAttr = prop.GetCustomAttribute<NodePortAttribute>();
        return portAttr == null || portAttr.AllowPropertyEdit;
    }

    /// <summary>
    /// 将节点定义的序列化 JSON 按属性声明类型还原到已有实例（实例由容器创建，保留依赖注入）。
    /// 类型转换完全交给 System.Text.Json，新增任意可序列化类型无需修改框架。
    /// </summary>
    public static void ApplySerialized(INodeDefinition definition, string? json)
    {
        if (string.IsNullOrEmpty(json)) return;

        var properties = GetPropertiesMap(definition.GetType());

        using var doc = JsonDocument.Parse(json);
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (!properties.TryGetValue(prop.Name, out var propInfo) || !propInfo.CanWrite) continue;

            var value = JsonSerializer.Deserialize(prop.Value.GetRawText(), propInfo.PropertyType);
            propInfo.SetValue(definition, value);
        }
    }

    public static INodeDefinition Clone(INodeDefinition source)
    {
        var type = source.GetType();

        var clone = IoC.GetInstance(type, null);

        //var fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance);
        //foreach (var field in fields)
        //{
        //    field.SetValue(clone, field.GetValue(source));
        //}

        //var props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        //foreach (var prop in props)
        //{
        //    if (!prop.CanRead || !prop.CanWrite || prop.GetIndexParameters().Length > 0) continue;
        //    prop.SetValue(clone, prop.GetValue(source));
        //}

        return (INodeDefinition)clone;
    }

    private record RuntimePortDefinition(string Name, string DisplayName, NodePortType PortType) : INodePortDefinition;
}
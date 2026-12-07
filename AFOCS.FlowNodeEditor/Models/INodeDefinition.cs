using System.ComponentModel;

namespace AFOCS.FlowNodeEditor.Models
{
    public interface INodePortDefinition
    {
        string Name { get; }
        string DisplayName { get; }
        NodePortType PortType { get; }
    }

    public interface INodeDefinition : INotifyPropertyChanged;

    /// <summary>
    /// 具有动态数量数据输入端口的节点定义。
    /// 端口数量由节点自身决定（例如随某个集合增删而变化），
    /// 由 NodeViewModel 在数量变化时重建对应的 Connector。
    /// </summary>
    public interface IDynamicInputPortNode
    {
        /// <summary>当前动态输入端口数量</summary>
        int DynamicInputCount { get; }

        /// <summary>动态输入端口数量变化时触发</summary>
        event EventHandler? DynamicInputsChanged;

        /// <summary>获取第 index 个动态输入端口的端口定义（端口名需稳定、可序列化）</summary>
        INodePortDefinition GetInputPort(int index);

        /// <summary>尝试将连接值写入第 index 个动态输入端口，成功返回 true</summary>
        bool TrySetInputValue(string portName, object? value);
    }

    /// <summary>
    /// 具有动态数量数据输出端口的节点定义。
    /// 端口数量由节点自身决定，由 NodeViewModel 在数量变化时重建对应的 Connector。
    /// 执行时节点在返回字典中以端口名作为 Key 输出对应值。
    /// </summary>
    public interface IDynamicOutputPortNode
    {
        /// <summary>当前动态输出端口数量</summary>
        int DynamicOutputCount { get; }

        /// <summary>动态输出端口数量变化时触发</summary>
        event EventHandler? DynamicOutputsChanged;

        /// <summary>获取第 index 个动态输出端口的端口定义（端口名需稳定、可序列化）</summary>
        INodePortDefinition GetOutputPort(int index);

        /// <summary>尝试读取最近一次执行产生的动态输出端口值；尚未执行过时返回 false</summary>
        bool TryGetOutputValue(string portName, out object? value);
    }

    /// <summary>端口定义的通用实现，供框架与动态端口节点复用</summary>
    public record PortDefinition(string Name, string DisplayName, NodePortType PortType) : INodePortDefinition;
}
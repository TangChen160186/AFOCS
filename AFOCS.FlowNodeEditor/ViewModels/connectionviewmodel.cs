using Caliburn.Micro;

namespace AFOCS.FlowNodeEditor.ViewModels;

/// <summary>
/// 连接 ViewModel —— NodifyEditor.Connections 中的每一项
/// Output = 源连接器（输出端口）, Input = 目标连接器（输入端口）
/// </summary>
public class ConnectionViewModel : PropertyChangedBase
{
    private readonly ConnectorViewModel _output;
    private readonly ConnectorViewModel _input;
    public ConnectorViewModel Output
    {
        get => _output;
        set => Set(ref field, value);
    }

    public ConnectorViewModel Input
    {
        get => _input;
        set => Set(ref field, value);
    }

    /// <summary>连接被折叠隐藏（任一端点节点被折叠隐藏时，连线也隐藏）</summary>
    public bool IsHidden
    {
        get;
        set => Set(ref field, value);
    }

    public ConnectionViewModel(ConnectorViewModel output, ConnectorViewModel input)
    {
        _output = output;
        _input = input;
        output.IsConnected = true;
        input.IsConnected = true;
    }

      
}
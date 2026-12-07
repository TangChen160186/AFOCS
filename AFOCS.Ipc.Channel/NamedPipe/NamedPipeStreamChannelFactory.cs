namespace AFOCS.Ipc.Channel.NamedPipe;

/// <summary>
/// 基于命名管道的通道工厂实现
/// </summary>
public class NamedPipeStreamChannelFactory : IChannelFactory
{
    private readonly string _name;

    /// <summary>
    /// 初始化命名管道通道工厂
    /// </summary>
    /// <param name="name">管道名称</param>
    public NamedPipeStreamChannelFactory(string name)
    {
        _name = name;
    }

    public IServerChannel CreateServerChannel(bool multipleClients)
    {
        return new NamedPipeStreamServerChannel(_name) { MultipleClients = multipleClients };
    }

    public IClientChannel CreateClientChannel(string host, bool autoConnect)
    {
        return new NamedPipeStreamClientChannel(_name, host, autoConnect);
    }

    public IDuplexClientChannel CreateDuplexClientChannel(string host, bool autoConnect)
    {
        return new NamedPipeStreamClientChannel(_name, host, autoConnect);
    }
}
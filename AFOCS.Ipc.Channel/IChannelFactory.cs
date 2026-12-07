namespace AFOCS.Ipc.Channel;

public interface IChannelFactory
{
    IServerChannel CreateServerChannel(bool multipleClients = false);
    IClientChannel CreateClientChannel(string host, bool autoConnect);
    IDuplexClientChannel CreateDuplexClientChannel(string host, bool autoConnect);
}
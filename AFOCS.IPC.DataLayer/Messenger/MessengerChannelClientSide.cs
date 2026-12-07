using AFOCS.Infrastructure;

using AFOCS.Ipc.Channel;
using AFOCS.Ipc.Channel.NamedPipe;

namespace AFOCS.IPC.DataLayer.Messenger;

public class MessengerChannelClientSide : IMessengerChannelClientSide
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);
    
    private readonly IClientChannel _clientChannel;

    public MessengerChannelClientSide(string channelName)
    {
        var factory = new NamedPipeStreamChannelFactory(channelName);
        var clientChannel = factory.CreateDuplexClientChannel(".", false);
        _clientChannel = clientChannel;
    }


    public bool Connect(TimeSpan timeout)
    {
        return _clientChannel.Connect(timeout);
    }

    public void Disconnect()
    {
        _clientChannel.Disconnect();
    }

    public Task<byte[]> SendAsync(byte[] data, TimeSpan? timeout = null)
    {
        var methodInfo = new MethodCallInfo
        {
            MethodSignature = "Send_byte[]",
            Parameters = [data]
        };

        return _clientChannel.CallForResultAsync(SerializationUtils.Serialize(methodInfo), timeout ?? TimeSpan.MaxValue);
    }
}
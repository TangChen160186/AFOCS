using AFOCS.Infrastructure;
using AFOCS.Ipc.Channel;

namespace AFOCS.IPC.DataLayer.Messenger;
using  AFOCS.Ipc.Channel.NamedPipe;

public class MessengerChannelServerSide : IMessengerChannelServerSide
{
    private readonly IServerChannel _serverChannel;
    public event Func<byte[], byte[]>? RemoteSentDataArrived;

    public MessengerChannelServerSide(string channelName)
    {
        var factory = new NamedPipeStreamChannelFactory(channelName);
        var serverChannel = factory.CreateServerChannel(true);
        serverChannel.HandleData = OnHandleData;
        _serverChannel = serverChannel;
    }




    public void Start()
    {
        _serverChannel.Start();
    }

    public void Stop()
    {
        _serverChannel.Stop();
    }

    public bool Stop(TimeSpan timeout)
    {
        var signal = new ManualResetEventSlim(false);
        Task.Run(() =>
        {
            Stop();
            signal.Set();
        });
        return signal.Wait(timeout);
    }

    private byte[] OnHandleData(byte[] arg)
    {
        try
        {
            var methodCallInfo =SerializationUtils.Deserialize<MethodCallInfo>(arg);
            
            switch (methodCallInfo.MethodSignature)
            {
                case "Send_byte[]":
                {
                    var data = methodCallInfo.Parameters[0];

                    var s = RemoteSentDataArrived?.Invoke(data);
                    return s;
                }
            }
            
        }
        catch (Exception e)
        {
            return SerializationUtils.Serialize(e);
        }

        return [];
    }
}
using AFOCS.Infrastructure;

namespace AFOCS.Ipc.Channel;


public class RequestToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public byte[] Data { get; set; }
    public bool RequestReturn { get; set; }
}


public class CloseChannelRequestToken : RequestToken
{
    public bool Ack{ get; set; }
}

public class BlockingRequestToken : RequestToken, IDisposable
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(1);
    public TimeSpan Timeout { get; set; } = DefaultTimeout;
    private readonly AutoResetEvent _blockUntilResult = new AutoResetEvent(false);

    public void SetData(byte[] data)
    {
        Data = data;
        _blockUntilResult.Set();
    }

    public void WaitUntilResult()
    {
        if (!_blockUntilResult.WaitOne(Timeout))
        {
            var methodCallInfo = SerializationUtils.Deserialize<MethodCallInfo>(Data);
            var exception = new TimeoutException($"{methodCallInfo.MethodSignature} could not receive the response during the period time.");
            SetData(SerializationUtils.Serialize(exception));
        }
    }

    public void Dispose()
    {
        _blockUntilResult?.Dispose();
    }
}
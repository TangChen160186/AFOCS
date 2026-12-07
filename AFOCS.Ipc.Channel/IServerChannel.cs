namespace AFOCS.Ipc.Channel;

public interface IServerChannel
{
    void Start();
    void Stop();
    Func<byte[], byte[]> HandleData { get; set; }
    Task<byte[]> CallForResultAsync(byte[] requestData, TimeSpan timeout);
    byte[] CallForResult(byte[] requestData, TimeSpan timeout);
    Task CallAsync(byte[] requestData);

    event EventHandler Disconnected;
}
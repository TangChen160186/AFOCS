namespace AFOCS.Ipc.Channel;

public interface IClientChannel
{
    bool Connect(TimeSpan timeout);
    void Disconnect();
    Task<byte[]> CallForResultAsync(byte[] requestData, TimeSpan timeout);
    Task CallAsync(byte[] requestData);
    byte[] CallForResult(byte[] requestData, TimeSpan timeout);
}
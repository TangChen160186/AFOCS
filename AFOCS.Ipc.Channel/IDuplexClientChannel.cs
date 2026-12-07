namespace AFOCS.Ipc.Channel;

public interface IDuplexClientChannel : IClientChannel
{
    Func<byte[], byte[]> HandleData { get; set; }
}
using AFOCS.IPC.DataLayer.Advanced;

namespace AFOCS.IPC.DataLayer.Messenger;

public interface IMessengerChannelClientSide : IMessengerChannel, IClientSide
{
    Task<byte[]> SendAsync(byte[] data, TimeSpan? timeout = null);
}
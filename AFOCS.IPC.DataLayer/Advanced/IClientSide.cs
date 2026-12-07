namespace AFOCS.IPC.DataLayer.Advanced;

public interface IClientSide
{
    bool Connect(TimeSpan timeout);
    void Disconnect();
}
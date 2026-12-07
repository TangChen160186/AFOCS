namespace AFOCS.IPC.DataLayer.Advanced;

public interface IServerSide
{
    void Start();
    void Stop();
    bool Stop(TimeSpan timeout);
}
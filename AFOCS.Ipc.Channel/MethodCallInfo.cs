namespace AFOCS.Ipc.Channel;

public class MethodCallInfo
{
    public string MethodSignature { get; set; }

    public List<byte[]> Parameters { get; set; }
}
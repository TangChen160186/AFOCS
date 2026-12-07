using System.IO.Pipes;
using AFOCS.Ipc.Channel.NamedPipe.EventArgs;

namespace AFOCS.Ipc.Channel.NamedPipe;

class NamedPipeStreamClientChannel : IDuplexClientChannel
{
    private PipeStreamDataChannel _client;
    private NamedPipeClientStream _namedPipeClient;
    private readonly string _name;
    private readonly string _host;
    private readonly bool _autoConnect;

    public NamedPipeStreamClientChannel(string name, string host, bool autoConnect = false)
    {
        _name = name;
        _host = host;
        _autoConnect = autoConnect;
        InitClient();
    }

    private void InitClient()
    {
        if (_client != null)
        {
            _client.Disconnected -= Client_Disconnected;
        }
        _namedPipeClient = new NamedPipeClientStream(_host, _name, PipeDirection.InOut, PipeOptions.Asynchronous);
        _client = new PipeStreamDataChannel(_namedPipeClient) { Identifier = _name };
        _client.Disconnected += Client_Disconnected;
    }

    private void Client_Disconnected(object sender, PipeStreamDisconnectionEventArgs e)
    {
        _namedPipeClient.Close();
        if (!_manualDisconnect && _autoConnect)
        {
            InitClient();
            Connect(TimeSpan.FromSeconds(5));
        }
    }

    public bool Connect(TimeSpan timeout)
    {
        try
        {
            _namedPipeClient.Connect((int)timeout.TotalMilliseconds);
            _client.Start();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool _disconnected;
    private bool _manualDisconnect;
    public void Disconnect()
    {
        if (_disconnected) return;
        _manualDisconnect = true;
        _client.Stop();
        _manualDisconnect = false;
        _disconnected = true;
    }

    public Func<byte[], byte[]>? HandleData
    {
        get => _client.OnHandleRequest;
        set => _client.OnHandleRequest = value;
    }

    public Task<byte[]> CallForResultAsync(byte[] requestData, TimeSpan timeout)
    {
        return _client.CallWithResultAsync(requestData, timeout);
    }

    public Task CallAsync(byte[] requestData)
    {
        _client.Call(requestData);
        return Task.CompletedTask;
    }

    public byte[] CallForResult(byte[] requestData, TimeSpan timeout)
    {
        return _client.CallWithResult(requestData, timeout);
    }
}
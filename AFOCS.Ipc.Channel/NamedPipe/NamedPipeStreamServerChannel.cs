using System.IO.Pipes;
using AFOCS.Ipc.Channel.NamedPipe.EventArgs;

namespace AFOCS.Ipc.Channel.NamedPipe;

class NamedPipeStreamServerChannel : IServerChannel
{
    private readonly List<PipeStreamDataChannel> _channels = new List<PipeStreamDataChannel>();
    private readonly string _name;

    public NamedPipeStreamServerChannel(string name)
    {
        _name = name;
    }

    public bool MultipleClients { get; set; }

    public void Start()
    {
        StartServer();
    }

    public void Stop()
    {
        List<PipeStreamDataChannel> channels;
        lock (_channels)
        {
            channels = _channels.ToList();
            _channels.Clear();
        }

        channels.ForEach(channel =>
        {
            channel.Stop();
        });

    }

    public Func<byte[], byte[]> HandleData { get; set; }

    public Task<byte[]> CallForResultAsync(byte[] requestData, TimeSpan timeout)
    {
        if (MultipleClients)
            throw new InvalidOperationException($"Can not be allowed when {nameof(MultipleClients)} is true.");
        var channel = _channels.FirstOrDefault();
        return channel?.CallWithResultAsync(requestData, timeout);
    }

    public byte[] CallForResult(byte[] requestData, TimeSpan timeout)
    {
        if (MultipleClients)
            throw new InvalidOperationException($"Can not be allowed when {nameof(MultipleClients)} is true.");
        var channel = _channels.FirstOrDefault();
        return channel?.CallWithResult(requestData, timeout);
    }

    public Task CallAsync(byte[] requestData)
    {
        List<PipeStreamDataChannel> channels;
        lock (_channels)
        {
            channels = _channels.ToList();
        }

        channels.ForEach(channel =>
        {
            try
            {
                channel.Call(requestData);
            }
            catch
            {
                //
            }
        });

        return Task.CompletedTask;
    }

    public event EventHandler Disconnected;

    private void StartServer()
    {
        var pipeServer = new NamedPipeServerStream(_name, PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);


        // Wait for a client to connect
        Console.WriteLine("Waiting for client connection...");
        pipeServer.BeginWaitForConnection(WaitForConnectionCallback, pipeServer); ;
    }

    private void Channel_Disconnected(object sender, PipeStreamDisconnectionEventArgs e)
    {
        var channel = (PipeStreamDataChannel)sender;
        channel.Disconnected -= Channel_Disconnected;
        lock (_channels)
        {
            _channels.Remove(channel);
            ((NamedPipeServerStream)channel.PipeStream)?.Disconnect();
        }
        Disconnected?.Invoke(this, System.EventArgs.Empty);
    }

    private void WaitForConnectionCallback(IAsyncResult ar)
    {
        var serverStream = (NamedPipeServerStream)ar.AsyncState;
        serverStream.EndWaitForConnection(ar);
        var channel = new PipeStreamDataChannel(serverStream)
        {
            MaxConcurrencyOfHandleProcess = 1,
            Identifier = _name,
            OnHandleRequest = HandleData
        };
        channel.Disconnected += Channel_Disconnected;
        lock (_channels)
        {
            _channels.Add(channel);
        }
        Console.WriteLine("Client connected.");
        channel.Start();
        if (MultipleClients)
        {
            StartServer();
        }
    }
}
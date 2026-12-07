using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using AFOCS.Infrastructure;
using AFOCS.Ipc.Channel.NamedPipe.EventArgs;

namespace AFOCS.Ipc.Channel.NamedPipe
{
    class PipeStreamDataChannel
    {
        public Func<byte[], byte[]> OnHandleRequest;
        internal readonly PipeStream PipeStream;
        private Thread _handleRequestWorkThread;
        private volatile bool _isStart;
        private int _maxConcurrencyOfHandleProcess = 1;
        private Thread _handleResponseWorkThread;
        private ConcurrentQueue<RequestToken> _requestQueue;
        private ManualResetEvent _requestResetEvent;
        private ConcurrentDictionary<Guid, Action<byte[]>> _requestsCallback;
        private ConcurrentQueue<RequestToken> _responseQueue;
        private ManualResetEvent _handleRequestResetEvent;
        private SemaphoreSlim _semaphore;
        private Thread _requestWorkThread;
        private ManualResetEvent _stopResetEvent;

        public PipeStreamDataChannel(PipeStream pipeStream)
        {
            this.PipeStream = pipeStream;
        }

        public event EventHandler<PipeStreamDisconnectionEventArgs> Disconnected;

        internal string Identifier { get; set; }

        public int MaxConcurrencyOfHandleProcess
        {
            get => _maxConcurrencyOfHandleProcess;
            set
            {
                if (value < 1)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), "Value must be greater than 0.");
                }

                if (_isStart)
                {
                    throw new InvalidOperationException("Can not be set after starting.");
                }
                _maxConcurrencyOfHandleProcess = value;
            }
        }

        public void Call(byte[] requestData)
        {
            Debug.WriteLine($"{DateTime.Now:HH:mm:ss.fff} Begin of Call for thread ID {Thread.CurrentThread.ManagedThreadId}");
            if (_isStart && !_stopResetEvent.WaitOne(0))
            {
                var callToken = new RequestToken { Data = requestData };
                _requestQueue.Enqueue(callToken);
                Debug.WriteLine($"{DateTime.Now:HH:mm:ss.fff} Call queue in Call for thread ID {Thread.CurrentThread.ManagedThreadId}");
                _requestResetEvent.Set();
            }
        }

        public byte[] CallWithResult(byte[] requestData, TimeSpan timeout)
        {
            Debug.WriteLine($"{DateTime.Now:HH:mm:ss.fff} Begin of CallWithResult for thread ID {Thread.CurrentThread.ManagedThreadId}");
            if (_isStart && !_stopResetEvent.WaitOne(0))
            {
                var callToken = new BlockingRequestToken { Data = requestData, RequestReturn = true, Timeout = timeout };
                _requestsCallback.TryAdd(callToken.Id, bytes => callToken.SetData(bytes));
                _requestQueue.Enqueue(callToken);
                Debug.WriteLine($"{DateTime.Now:HH:mm:ss.fff} Call queue in CallWithResult for thread ID {Thread.CurrentThread.ManagedThreadId}");
                _requestResetEvent.Set();
                callToken.WaitUntilResult();
                return callToken.Data;
            }
            return Array.Empty<byte>();
        }

        public Task<byte[]> CallWithResultAsync(byte[] requestData, TimeSpan timeout)
        {
            Debug.WriteLine($"{DateTime.Now:HH:mm:ss.fff} Begin of CallWithResultAsync for thread ID {Thread.CurrentThread.ManagedThreadId}");
            if (_isStart && !_stopResetEvent.WaitOne(0))
            {
                var tsc = new TaskCompletionSource<byte[]>();
                var callToken = new BlockingRequestToken { Data = requestData, RequestReturn = true, Timeout = timeout };
                _requestsCallback.TryAdd(callToken.Id, bytes => tsc.SetResult(bytes));
                _requestQueue.Enqueue(callToken);
                Debug.WriteLine($"{DateTime.Now:HH:mm:ss.fff} Call queue in CallWithResultAsync for thread ID {Thread.CurrentThread.ManagedThreadId}");
                _requestResetEvent.Set();
                return tsc.Task;
            }
            return Task.FromResult(Array.Empty<byte>());
        }
        public void Start()
        {
            lock (this)
            {
                if (_isStart) return;

                _requestQueue = new ConcurrentQueue<RequestToken>();
                _requestsCallback = new ConcurrentDictionary<Guid, Action<byte[]>>();
                _responseQueue = new ConcurrentQueue<RequestToken>();
                _handleRequestResetEvent = new ManualResetEvent(false);
                _requestResetEvent = new ManualResetEvent(false);

                _stopResetEvent = new ManualResetEvent(false);
                _semaphore = new SemaphoreSlim(MaxConcurrencyOfHandleProcess);
                _requestWorkThread = new Thread(SendRequest)
                {
                    IsBackground = true,
                    Name = $"SendRequest-Thread_{Identifier}"
                };
                _requestWorkThread.Start();

                _handleResponseWorkThread = new Thread(HandleResponse)
                {
                    IsBackground = true,
                    Name = $"HandleResponse-Thread_{Identifier}"
                };
                _handleResponseWorkThread.Start();

                _handleRequestWorkThread = new Thread(HandleRequest)
                {
                    IsBackground = true,
                    Name = $"HandleRequest-Thread_{Identifier}"
                };
                _handleRequestWorkThread.Start();
                _isStart = true;
            }
        }

        public void Stop()
        {
            lock (this)
            {
                if (_isStart)
                {
                    _stopResetEvent.Set();
                    SendStopSignal(false);
                    StopImpl();
                }
            }
        }

        protected virtual void OnDisconnected()
        {
            if (Disconnected != null)
            {
                Disconnected.Invoke(this, new PipeStreamDisconnectionEventArgs());
            }
        }

        private void HandleInThreadPool(RequestToken requestToken)
        {
            if (!_stopResetEvent.WaitOne(0))
            {
                _semaphore.Wait();
                try
                {
                    ThreadPool.QueueUserWorkItem((r) => { HandleRequestImpl((RequestToken)r); }, requestToken);
                }
                catch
                {
                    //
                }
                finally
                {
                    _semaphore.Release();
                }
            }
        }

        private void HandleRequest(RequestToken requestToken)
        {
            if (!_stopResetEvent.WaitOne(0))
            {
                _responseQueue.Enqueue(requestToken);
                _handleRequestResetEvent.Set();
            }
        }

        private void HandleRequest()
        {
            try
            {
                while (true)
                {
                    if (!_stopResetEvent.WaitOne(0))
                    {
                        _handleRequestResetEvent.WaitOne();
                        while (_responseQueue.Count > 0)
                        {
                            if (_responseQueue.TryDequeue(out var requestToken))
                            {
                                Debug.WriteLine($"Handle request type {requestToken.GetType()}");
                                var concurrencyMode = MaxConcurrencyOfHandleProcess > 1;
                                if (concurrencyMode)
                                {
                                    HandleInThreadPool(requestToken);
                                }
                                else
                                {
                                    HandleRequestImpl(requestToken);
                                }
                            }
                        }

                        _handleRequestResetEvent.Reset();
                    }
                    else
                    {
                        return;
                    }
                }
            }
            catch
            {
                //
            }
        }

        private void HandleRequestImpl(RequestToken rt)
        {
            try
            {
                var data = OnHandleRequest(rt.Data);
                if (rt.RequestReturn)
                {
                    rt.Data = data;
                    var wrappedRequest = SerializationUtils.Serialize(rt);
                    if (PipeStream.IsConnected)
                    {
                        PipeStream.SendMessageOnPipe(wrappedRequest);
                    }
                    else
                    {
                        _stopResetEvent.Set();
                        ThreadPool.QueueUserWorkItem(_ =>
                        {
                            OnDisconnected();
                        });
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is ObjectDisposedException)
            {
                _stopResetEvent.Set();
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    StopImpl();
                    OnDisconnected();
                });
            }
            catch
            {
                //
            }
        }

        private void HandleResponse()
        {
            bool isAck = false;
            bool waitFinish = false;
            while (true)
            {
                try
                {
                    if (PipeStream.IsConnected)
                    {
                        var data = PipeStream.ReceiveMessageFromPipe();
                        if (data == null || data.Length == 0) continue;
                        var requestToken = SerializationUtils.Deserialize<RequestToken>(data);

                        Debug.WriteLine($"Request type received: {requestToken.GetType()}");

                        if (!(requestToken is CloseChannelRequestToken closeChannelRequestToken))
                        {
                            if (_requestsCallback.TryGetValue(requestToken.Id, out var callback))
                            {
                                _requestsCallback.TryRemove(requestToken.Id, out _);
                                ThreadPool.QueueUserWorkItem(_ => callback(requestToken.Data));

                                // have no idea why this case happens. It won't occur in individual apps, but occurs in unit tests.
                                if (_requestsCallback.Count == 0 && waitFinish)
                                {
                                    break;
                                }
                            }
                            else
                            {
                                HandleRequest(requestToken);
                            }
                        }
                        else
                        {
                            isAck = closeChannelRequestToken.Ack;
                            Debug.WriteLine($"CloseChannelRequestToken request Ack: {isAck}.");

                            if (!isAck)
                            {
                                _stopResetEvent.Set();
                                SendStopSignal(true);
                                Debug.WriteLine("Receiver adds CloseChannelRequestToken request.");
                            }

                            if (_requestsCallback.Count > 0)
                            {
                                Debug.WriteLine("_requestsCallback.Count > 0.");
                                waitFinish = true;
                                continue;
                            }
                            break;
                        }
                    }
                    else
                    {
                        break;
                    }
                }
                catch (Exception e)
                {
                    //
                }
            }

            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (!isAck) // As the sender already call StopImpl.
                {
                    StopImpl();
                }

                OnDisconnected();
            });

        }

        private void SendRequest()
        {
            try
            {
                while (true)
                {
                    if (_stopResetEvent.WaitOne(0)) return;

                    _requestResetEvent.WaitOne();
                    while (_requestQueue.Count > 0)
                    {
                        if (_requestQueue.TryPeek(out var requestToken))
                        {
                            try
                            {
                                Debug.WriteLine($"Send request type {requestToken.GetType()}");
                                var wrappedRequest = SerializationUtils.Serialize(requestToken);
                                if (PipeStream.IsConnected)
                                {
                                    PipeStream.SendMessageOnPipe(wrappedRequest);
                                    _requestQueue.TryDequeue(out _);
                                }
                                else
                                {
                                    _stopResetEvent.Set();
                                    _requestQueue.TryDequeue(out _);
                                    ThreadPool.QueueUserWorkItem(_ => { OnDisconnected(); });
                                    return;
                                }
                            }
                            catch (Exception e) when (e is IOException || e is ObjectDisposedException)
                            {
                                _stopResetEvent.Set();
                                ThreadPool.QueueUserWorkItem(_ => { OnDisconnected(); });
                                return;
                            }
                            catch (Exception e)
                            {
                                _requestQueue.TryDequeue(out _);
                                Debug.WriteLine($"Failed to handle request {requestToken.GetType()}, e: {e}");
                                if (requestToken.Data != null)
                                {
                                    var methodInfo = SerializationUtils.Deserialize<MethodCallInfo>(requestToken.Data);
                                    Debug.WriteLine($"Failed to handle request {methodInfo.MethodSignature}, e: {e}");
                                }
                            }
                        }
                    }

                    _requestResetEvent.Reset();
                }
            }
            catch
            {
                //
            }
        }

        private void SendStopSignal(bool ack)
        {
            var callToken = new CloseChannelRequestToken { Ack = ack };
            _requestQueue.Enqueue(callToken);
            _requestResetEvent.Set();
        }

        private void StopImpl()
        {
            lock (this)
            {
                if (_isStart)
                {
                    try
                    {
                        _handleRequestResetEvent.Set();
                        _requestResetEvent.Set();
                        if (!_requestWorkThread.Join(500))
                        {
                            _requestResetEvent.Set();
                            _requestWorkThread.Join(500);
                        }

                        if (!_handleRequestWorkThread.Join(500))
                        {
                            _handleRequestResetEvent.Set();
                            _handleRequestWorkThread.Join(500);
                        }
                        _handleResponseWorkThread.Join();
                        _requestWorkThread.Interrupt();
                        _handleResponseWorkThread.Interrupt();
                        _handleRequestWorkThread.Interrupt();

                        _handleRequestResetEvent.Dispose();
                        _requestResetEvent?.Dispose();
                        _stopResetEvent?.Dispose();
                        _semaphore?.Dispose();

                        _isStart = false;
                    }
                    catch
                    {
                        //
                    }
                }
            }
        }
    }
}
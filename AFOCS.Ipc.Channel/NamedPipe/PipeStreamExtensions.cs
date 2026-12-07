using System.Diagnostics;
using System.IO.Pipes;

namespace AFOCS.Ipc.Channel.NamedPipe;

public static class PipeStreamExtensions
{
    public static void SendMessageOnPipe(this PipeStream pipe, byte[] messageToSend)
    {
        var serializedMessage = messageToSend;
        var messageLength = serializedMessage.Length;
        var serializedLength = BitConverter.GetBytes(messageLength);

        var combinedBuffer = new byte[4 + messageLength];
        Buffer.BlockCopy(serializedLength, 0, combinedBuffer, 0, 4);
        Buffer.BlockCopy(serializedMessage, 0, combinedBuffer, 4, messageLength);

        lock (pipe)
        {
            pipe.Write(combinedBuffer, 0, combinedBuffer.Length);
            pipe.WaitForPipeDrain();
        }
    }

    public static byte[] ReceiveMessageFromPipe(this PipeStream pipe)
    {
        var readIntervalTimeout = TimeSpan.FromSeconds(1);
        // Read the initial 4 bytes which indicates the remaining bytes which make up the actual message
        var lengthBuffer = new byte[4];
        var lengthBytesRead = ReadBufferFromPipe(lengthBuffer, pipe, lengthBuffer.Length, readIntervalTimeout);

        if (lengthBytesRead == 0)
        {
            // no bytes were read. The pipe has probably been shut down, so return nothing
            return null;
        }

        if (lengthBytesRead != 4)
        {
            // ---- this should not be too bad of a situation, as if it only read a small number of bytes then that 
            // means additional data is not waiting.
            throw new Exception("Error reading length bytes from named pipe");
        }

        // Creates a buffer sufficient to hold the entire message;
        var messageLength = BitConverter.ToInt32(lengthBuffer, 0);
        var buffer = new byte[messageLength];
        if (messageLength > 0)
        {
            var readBytes = ReadBufferFromPipe(buffer, pipe, messageLength, readIntervalTimeout);
            if (readBytes != messageLength)
            {
                throw new Exception("Failed to receive message correctly.");
            }
        }

        // Deserialize the message
        return buffer;
    }


    private static int ReadBufferFromPipe(byte[] buffer, PipeStream pipe, int lengthToRead, TimeSpan readIntervalTimeout)
    {
        var timer = Stopwatch.StartNew();
        var readBytes = pipe.Read(buffer, 0, lengthToRead);
        while (readBytes < lengthToRead && timer.Elapsed < readIntervalTimeout)
        {
            var readLength = pipe.Read(buffer, readBytes, lengthToRead - readBytes);
            if (readLength == 0)
            {
                Thread.SpinWait(10);
            }
            else
            {
                timer.Restart();
            }
            readBytes += readLength;
        }

        timer.Stop();
        return readBytes;
    }
}
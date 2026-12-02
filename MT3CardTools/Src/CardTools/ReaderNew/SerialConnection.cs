using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.IO;
using System.IO.Ports;
using System.IO.Pipes;

using MT3CardTools.Src.Helpers;
using MT3CardTools.Src.Logging;
using System.Threading;

namespace MT3CardTools.Src.CardTools.ReaderNew
{
    class SerialConnection : IDisposable
    {
        const int CONNECT_TIMEOUT = 1000;
        const int READ_TIMEOUT = 1000;
        const int WRITE_TIMEOUT = 1000;

        public enum EPortType
        {
            COM,
            Pipe
        }

        public string PortName { get; }
        public EPortType PortType { get; }
        public bool IsOpen { get; protected set; }
        public Exception LastError { get; protected set; }
        private SerialPort Port { get; }
        private NamedPipeClientStream Pipe { get; }

        public SerialConnection(string port, EPortType type)
        {
            PortType = type;
            switch (PortType)
            {
                case EPortType.COM:
                    Port = new SerialPort(port);
                    Port.ReadTimeout = READ_TIMEOUT;
                    Port.WriteTimeout = WRITE_TIMEOUT;
                    break;
                case EPortType.Pipe:
                    Pipe = new NamedPipeClientStream(".", port, PipeDirection.InOut, PipeOptions.Asynchronous);
                    break;
            }
        }

        public void SetCOMParameters(int baudRate, Parity parity)
        {
            if (PortType == EPortType.COM)
            {
                Port.BaudRate = baudRate;
                Port.Parity = parity;
                Port.DataBits = 8;
                Port.StopBits = StopBits.One;
                Port.Handshake = Handshake.None;
                Log.Info($"SetCOMParameters: Updated to Baud:{Port.BaudRate},Parity:{Port.Parity},DataBits:{Port.DataBits},StopBits:{Port.StopBits},Flow:{Port.Handshake}");
            }
        }

        public async Task OpenAsync()
        {
            try
            {
                switch (PortType)
                {
                    case EPortType.COM:
                        Port.Open();
                        break;
                    case EPortType.Pipe:
                        await Pipe.ConnectAsync(CONNECT_TIMEOUT);
                        break;
                }
                Log.Info($"Open: Port opened!");
                IsOpen = true;
            }
            catch (Exception ex)
            {
                Log.Error($"Open: Failed to open {PortName}: {ex.GetType().Name}: {ex.Message}");
                LastError = ex;
            }
        }
        public void Open() => OpenAsync().GetAwaiter().GetResult();

        // Max number of unexpected bytes we skip while waiting for a marker before giving up.
        const int MAX_JUNK_BYTES = 512;

        public async Task ReadAckAsync(CancellationToken? cToken = null)
        {
            if (!IsOpen)
                return;
            for (int junk = 0; junk < MAX_JUNK_BYTES; junk++)
            {
                var mark = await ReadByteAsync(cToken);
                if (mark == null || mark == 0xFF)  // timeout / closed
                {
                    Log.Warn("ReadAck: No ACK received (timeout)");
                    return;
                }
                if (mark == ReaderConstants.ACK)
                {
                    Log.Info($"ReadAck: Got!");
                    return;
                }
            }
            Log.Error("ReadAck: Too many unexpected bytes, giving up");
        }
        public void ReadAck() => ReadAckAsync().GetAwaiter().GetResult();

        public async Task<byte[]> ReadDataAsync(CancellationToken? cToken = null)
        {
            if (!IsOpen)
                return null;
            byte? mark = null;
            for (int junk = 0; junk < MAX_JUNK_BYTES; junk++)
            {
                mark = await ReadByteAsync(cToken);
                if (mark == null || mark == 0xFF)
                    return null;
                if (mark == ReaderConstants.STX)
                    break;
                mark = null;  // not a frame start, keep scanning
            }
            if (mark == null)
            {
                Log.Error("ReadData: Too many bytes without STX, giving up");
                return null;
            }

            var payloadSize = await ReadByteAsync(cToken);
            if (payloadSize == null)
                return null;
            Log.Debug($"ReadData: Got STX! Payload size: {payloadSize}");
            using (var ms = new MemoryStream())
            {
                for (int i=0; i<payloadSize; i++)
                {
                    var b = await ReadByteAsync(cToken);
                    if (b == null)
                        return null;
                    if (i == payloadSize - 2 && b == ReaderConstants.ETX)
                    {
                        var checksum = await ReadByteAsync(cToken);
                        if (checksum == null)
                            return null;
                        ms.Flush();
                        var data = ms.ToArray();
                        var calcSum = ReaderConstants.Checksum(data.Concat(new byte[] { (byte)b }).ToArray(), (byte)payloadSize);
                        if (checksum != calcSum)
                        {
                            Log.Error($"ReadData: Checksum error! Expected:{calcSum},Got:{checksum}");
                            return null;
                        }
                        Log.Info($"ReadData: Read {payloadSize + 2} bytes!");
                        return data;
                    }
                    ms.WriteByte((byte)b);
                }
                Log.Error($"ReadData: Reached end of payload but have not encountered an ETX?");
                return null;
            }
        }
        public byte[] ReadData(CancellationToken? cToken = null) => ReadDataAsync(cToken).GetAwaiter().GetResult();

        public async Task WriteEnqAsync(CancellationToken? cToken = null)
        {
            if (!IsOpen)
                return;
            await WriteByteAsync(ReaderConstants.ENQ, cToken);
            Log.Info($"WriteEnq: Done!");
        }
        public void WriteEnq() => WriteEnqAsync().GetAwaiter().GetResult();

        public async Task WriteDataAsync(byte[] data, CancellationToken? cToken = null)
        {
            data = data.Concat(new byte[] { ReaderConstants.ETX }).ToArray();
            var len = data.Length + 1;
            await WriteByteAsync(ReaderConstants.STX, cToken);
            await WriteByteAsync((byte)len, cToken);
            await WriteAsync(data, cToken);
            await WriteByteAsync(ReaderConstants.Checksum(data, (byte)len), cToken);
            Log.Info($"WriteData: Wrote {len + 2} bytes!");
        }
        public void WriteData(byte[] data) => WriteDataAsync(data).GetAwaiter().GetResult();

        private async Task<byte?> ReadByteAsync(CancellationToken? cToken = null) =>
            PortType == EPortType.COM ? await Port.ReadByteAsync(cToken) : await Pipe.ReadByteAsync(cToken);
        private async Task WriteAsync(byte[] b, CancellationToken? cToken = null)
        {
            if (PortType == EPortType.COM)
                await Port.WriteAsync(b, cToken);
            else
                await Pipe.WriteAsync(b, cToken);
        }
        private async Task WriteByteAsync(byte b, CancellationToken? cToken = null) => await WriteAsync(new byte[] { b }, cToken);

        public void Close()
        {
            switch (PortType)
            {
                case EPortType.COM:
                    Port.Close();
                    break;
                case EPortType.Pipe:
                    Pipe.Close();
                    break;
            }
            Log.Info($"Close: Closed connection.");
            IsOpen = false;
        }

        public void Dispose()
        {
            switch (PortType)
            {
                case EPortType.COM:
                    Port.Dispose();
                    break;
                case EPortType.Pipe:
                    Pipe.Dispose();
                    break;
            }
        }
    }
}

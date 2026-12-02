using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.IO.Ports;

using MT3CardTools.Src.CardTools.ReaderNew.Models;
using System.Threading;

namespace MT3CardTools.Src.CardTools.ReaderNew
{
    class ReaderConnection : IDisposable
    {
        public SerialConnection Port { get; }

        public bool IsOpen => Port.IsOpen;
        public IResponse LastResponse { get; protected set; }

        private CancellationToken? _cancelToken;

        public ReaderConnection(string port, SerialConnection.EPortType portType, int baudRate = 38400, Parity parity = Parity.Even)
        {
            Port = new SerialConnection(port, portType);
            Port.SetCOMParameters(baudRate, parity);
        }

        public async Task Open(CancellationToken? cancelToken = null)
        {
            _cancelToken = cancelToken;
            await Port.OpenAsync();
        }

        public async Task<Init.Response> Init(bool arg0, bool arg1)
        {
            var req = new Init.Request
            {
                Arg0 = arg0,
                Arg1 = arg1
            };
            await Port.WriteDataAsync(req.Serialize(), _cancelToken);
            await ReadAckWriteEnq();
            return await AwaitResponse<Init.Response>();
        }

        public async Task<GetStatus.Response> GetStatus()
        {
            var req = new GetStatus.Request();
            await Port.WriteDataAsync(req.Serialize(), _cancelToken);
            await ReadAckWriteEnq();
            return await AwaitResponse<GetStatus.Response>();
        }

        public async Task<GetVersion.Response> GetVersion()
        {
            var req = new GetVersion.Request();
            await Port.WriteDataAsync(req.Serialize(), _cancelToken);
            await ReadAckWriteEnq();
            return await AwaitResponse<GetVersion.Response>();
        }

        public async Task<Read.Response> Read(Read.EMode mode, bool parity, Read.ETrack track)
        {
            var req = new Read.Request
            {
                Mode = mode,
                Parity = parity,
                Track = track
            };
            await Port.WriteDataAsync(req.Serialize(), _cancelToken);
            await ReadAckWriteEnq();
            return await AwaitResponse<Read.Response>();
        }

        public async Task<Write.Response> Write(Write.EMode mode, bool parity, Write.ETrack track, byte[] data)
        {
            var req = new Write.Request
            {
                Mode = mode,
                Parity = parity,
                Track = track,
                Data = data
            };
            await Port.WriteDataAsync(req.Serialize(), _cancelToken);
            await ReadAckWriteEnq();
            return await AwaitResponse<Write.Response>();
        }

        public async Task<PrintImage.Response> PrintImage(ushort nXw, ushort nYw, ushort nXp, ushort nYp, byte[] data)
        {
            for (int i=0; i<data.Length; i += 237)
            {
                var req = new PrintImage.Request
                {
                    Mode = 0x30,
                    BuffClr = 0x30,
                    Rect = new System.Drawing.Rectangle(nXp, nYp, nXw, nYw),
                    SequenceNum = (byte)(i / 237),
                    SequenceCount = (byte)(data.Length / 237),
                    Data = data.Skip(i).Take(Math.Min(data.Length - i, 237)).ToArray()
                };
                await Port.WriteDataAsync(req.Serialize(), _cancelToken);
                await Port.ReadAckAsync(_cancelToken);
            }
            await Port.WriteEnqAsync(_cancelToken);
            return await AwaitResponse<PrintImage.Response>();
        }

        public async Task<GetCard.Response> GetCard(bool dispense)
        {
            var req = new GetCard.Request
            {
                Dispense = dispense
            };
            await Port.WriteDataAsync(req.Serialize(), _cancelToken);
            await ReadAckWriteEnq();
            return await AwaitResponse<GetCard.Response>();
        }

        public async Task<Eject.Response> Eject()
        {
            var req = new Eject.Request();
            await Port.WriteDataAsync(req.Serialize(), _cancelToken);
            await ReadAckWriteEnq();
            return await AwaitResponse<Eject.Response>();
        }

        public async Task<Cancel.Response> Cancel()
        {
            var req = new Cancel.Request();
            await Port.WriteDataAsync(req.Serialize(), _cancelToken);
            await ReadAckWriteEnq();
            return await AwaitResponse<Cancel.Response>();
        }

        public async Task<T> GenericEnq<T>(TimeSpan? timeout = null) where T : class, IResponse, new()
        {
            await Port.WriteEnqAsync(_cancelToken);
            return await AwaitResponse<T>(timeout);
        }

        /// <summary>Max time we keep polling a command that reports "executing" before giving up.</summary>
        public TimeSpan CommandTimeout { get; set; } = TimeSpan.FromSeconds(30);

        /// <summary>
        /// Reads responses until the reader reports something other than "executing command".
        /// Returns null on read failure, cancellation or when the timeout elapses.
        /// </summary>
        private async Task<T> AwaitResponse<T>(TimeSpan? timeout = null) where T : class, IResponse, new()
        {
            var deadline = DateTime.UtcNow + (timeout ?? CommandTimeout);
            while (true)
            {
                if (_cancelToken.HasValue && _cancelToken.Value.IsCancellationRequested)
                    return null;
                var res = GetObject<T>(await Port.ReadDataAsync(_cancelToken));
                if (res == null)
                    return null;
                if (res.S != ReaderConstants.ES.ExecutingCommand)
                    return res;
                if (DateTime.UtcNow > deadline)
                {
                    Logging.Log.Error($"AwaitResponse: Timed out waiting for {typeof(T).FullName}");
                    return null;
                }
                await Port.WriteEnqAsync(_cancelToken);
            }
        }

        private async Task ReadAckWriteEnq()
        {
            await Port.ReadAckAsync(_cancelToken);
            await Port.WriteEnqAsync(_cancelToken);
        }

        private T GetObject<T>(byte[] data) where T : class, IResponse, new()
        {
            if (data == null)
                return null;
            IResponse c = new T();
            c.FromData(data);
            LastResponse = c;
            return (T)c;
        }

        public void Close() => Port.Close();
        public void Dispose() => Port.Dispose();
    }
}

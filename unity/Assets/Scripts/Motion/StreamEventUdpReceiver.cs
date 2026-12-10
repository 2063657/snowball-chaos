using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace SnowballChaos.Motion
{
    /// <summary>
    /// Listens on UDP port 5006 for external danmaku/gift trigger events
    /// from TikTokLive, twitchio, TikFinity, or Streamer.bot.
    /// </summary>
    public class StreamEventUdpReceiver : MonoBehaviour
    {
        [SerializeField] private int listenPort = 5006;

        private UdpClient _client;
        private Thread _thread;
        private volatile bool _running;
        private readonly ConcurrentQueue<StreamEventPacket> _queue = new ConcurrentQueue<StreamEventPacket>();

        public event Action<StreamEventPacket> OnStreamEvent;

        private void OnEnable()
        {
            StartReceiver();
        }

        private void OnDisable()
        {
            StopReceiver();
        }

        public void StartReceiver()
        {
            if (_running) return;

            try
            {
                _client = new UdpClient(listenPort);
                _client.Client.ReceiveTimeout = 500;
                _running = true;
                _thread = new Thread(ReceiveLoop)
                {
                    Name = "StreamEventUdpReceiver",
                    IsBackground = true
                };
                _thread.Start();
                Debug.Log($"[StreamEventUdpReceiver] Listening on UDP 127.0.0.1:{listenPort}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[StreamEventUdpReceiver] Failed to bind UDP port {listenPort}: {ex.Message}");
            }
        }

        public void StopReceiver()
        {
            _running = false;
            try
            {
                _client?.Close();
            }
            catch
            {
                // Ignore shutdown close error
            }
            _client = null;

            if (_thread != null && _thread.IsAlive)
            {
                _thread.Join(500);
            }
            _thread = null;
        }

        private void ReceiveLoop()
        {
            var remoteEp = new IPEndPoint(IPAddress.Any, 0);
            while (_running)
            {
                try
                {
                    byte[] data = _client.Receive(ref remoteEp);
                    if (data == null || data.Length == 0) continue;

                    string json = Encoding.UTF8.GetString(data);
                    StreamEventPacket evt = JsonUtility.FromJson<StreamEventPacket>(json);
                    if (evt != null && !string.IsNullOrEmpty(evt.type))
                    {
                        _queue.Enqueue(evt);
                    }
                }
                catch (SocketException)
                {
                    // Timeout or closed
                }
                catch (Exception ex)
                {
                    if (_running)
                    {
                        Debug.LogWarning($"[StreamEventUdpReceiver] Parse warning: {ex.Message}");
                    }
                }
            }
        }

        private void Update()
        {
            while (_queue.TryDequeue(out StreamEventPacket evt))
            {
                OnStreamEvent?.Invoke(evt);
            }
        }
    }
}

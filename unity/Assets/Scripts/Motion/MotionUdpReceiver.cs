using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace SnowballChaos.Motion
{
    /// <summary>
    /// Listens on UDP port 5005 for YOLO11-Pose JSON packets from Python motion/pose_sender.py.
    /// Safe for multi-threaded reception; exposes latest pose and edge-triggered jump deltas on the main thread.
    /// </summary>
    public class MotionUdpReceiver : MonoBehaviour
    {
        [Header("UDP Settings")]
        [SerializeField] private int listenPort = 5005;
        [SerializeField] private float staleTimeoutSeconds = 0.5f;

        private UdpClient _client;
        private Thread _thread;
        private volatile bool _running;

        private readonly object _lock = new object();
        private PosePacket _latestPacket;
        private float _lastReceiveRealtime = -999f;
        private int _lastSeq = -1;
        private int _receivedCount;
        private int _pendingJumpIncrements;
        private int _lastSeenJumpCount = -1;

        public PosePacket LatestPose { get; private set; } = new PosePacket();
        public bool IsConnected => (Time.realtimeSinceStartup - LastReceiveTime) <= staleTimeoutSeconds;
        public float LastReceiveTime { get; private set; } = -999f;
        public int TotalPacketsReceived { get; private set; }

        public event Action<int> OnJumpTriggered;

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
                    Name = "MotionUdpReceiver",
                    IsBackground = true
                };
                _thread.Start();
                Debug.Log($"[MotionUdpReceiver] Listening on UDP 127.0.0.1:{listenPort}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[MotionUdpReceiver] Failed to bind UDP port {listenPort}: {ex.Message}");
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
                // Ignore socket close exceptions during shutdown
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
                    PosePacket packet = JsonUtility.FromJson<PosePacket>(json);
                    if (packet == null) continue;

                    lock (_lock)
                    {
                        if (packet.seq > _lastSeq || (_lastSeq - packet.seq) > 1000)
                        {
                            _lastSeq = packet.seq;
                            _latestPacket = packet;
                            _receivedCount++;

                            int jc = packet.actions != null ? packet.actions.jump_count : 0;
                            if (_lastSeenJumpCount < 0)
                            {
                                _lastSeenJumpCount = jc;
                            }
                            else if (jc > _lastSeenJumpCount)
                            {
                                _pendingJumpIncrements += (jc - _lastSeenJumpCount);
                                _lastSeenJumpCount = jc;
                            }
                            else if (jc < _lastSeenJumpCount)
                            {
                                // Python side pressed [R] reset
                                _lastSeenJumpCount = jc;
                            }
                        }
                    }
                }
                catch (SocketException)
                {
                    // Timeout or socket closed
                }
                catch (Exception ex)
                {
                    if (_running)
                    {
                        Debug.LogWarning($"[MotionUdpReceiver] Packet parse warning: {ex.Message}");
                    }
                }
            }
        }

        private void Update()
        {
            PosePacket snapshot = null;
            int jumpDelta = 0;
            int rxCount = 0;

            lock (_lock)
            {
                if (_latestPacket != null)
                {
                    snapshot = _latestPacket;
                    _latestPacket = null;
                    _lastReceiveRealtime = Time.realtimeSinceStartup;
                }
                jumpDelta = _pendingJumpIncrements;
                _pendingJumpIncrements = 0;
                rxCount = _receivedCount;
            }

            if (snapshot != null)
            {
                LatestPose = snapshot;
                LastReceiveTime = _lastReceiveRealtime;
            }
            TotalPacketsReceived = rxCount;

            if (jumpDelta > 0)
            {
                OnJumpTriggered?.Invoke(jumpDelta);
            }
        }

        /// <summary>
        /// Converts a normalized Python keypoint (top-left origin) to Unity Viewport coords (bottom-left origin).
        /// </summary>
        public static Vector2 ToUnityViewport(JointPoint jp)
        {
            return new Vector2(Mathf.Clamp01(jp.x), 1f - Mathf.Clamp01(jp.y));
        }
    }
}

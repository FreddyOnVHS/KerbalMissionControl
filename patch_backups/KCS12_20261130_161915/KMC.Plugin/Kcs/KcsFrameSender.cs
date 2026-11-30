using System;
using System.Collections;
using System.Net;
using System.Net.Sockets;
using UnityEngine;

namespace KMC.Plugin.Kcs
{
    // KCS 1.1: one independent, read-only camera; main-thread render and capture.
    // A bounded, loopback-only request/fragment protocol. No Kerbcast dependency.
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class KcsFrameSender : MonoBehaviour
    {
        private const int RequestPort = 5060;
        private const int FramePort = 5061;
        private const int Width = 480;
        private const int Height = 270;
        private const int ChunkPayload = 1200;
        private const float CapturePeriod = 0.5f;
        private const float RequestExpiry = 2.5f;
        private static readonly byte[] Magic = { (byte)'K', (byte)'C', (byte)'S', (byte)'2' };
        private UdpClient _requests;
        private UdpClient _frames;
        private IPEndPoint _frameTarget;
        private float _lastRequest = -100f;
        private float _lastCapture = -100f;
        private bool _capturing;
        private bool _ending;
        private bool _eventSubscribed;
        private int _selectedView;
        private uint _frameId;
        private GameObject _cameraObject;
        private Camera _camera;
        private RenderTexture _target;
        private Texture2D _readback;

        private void Start()
        {
            try
            {
                _requests = new UdpClient(new IPEndPoint(IPAddress.Loopback, RequestPort));
                _frames = new UdpClient();
                _frameTarget = new IPEndPoint(IPAddress.Loopback, FramePort);
                GameEvents.onGameSceneLoadRequested.Add(OnSceneLoadRequested);
                _eventSubscribed = true;
                Debug.Log("[KCS] 1.1 independent camera ready; waiting for CAM viewer");
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[KCS] Socket startup skipped: " + ex.Message);
                StopService();
            }
        }

        private void Update()
        {
            if (_ending || _requests == null || _frames == null) return;
            try
            {
                int n = 0;
                while (_requests.Available > 0 && n++ < 12)
                {
                    IPEndPoint source = new IPEndPoint(IPAddress.Any, 0);
                    byte[] request = _requests.Receive(ref source);
                    if (!IPAddress.Loopback.Equals(source.Address) || request.Length != 5 ||
                        request[0] != Magic[0] || request[1] != Magic[1] ||
                        request[2] != Magic[2] || request[3] != Magic[3] || request[4] > 2)
                        continue;
                    _lastRequest = Time.realtimeSinceStartup;
                    _selectedView = request[4];
                }
            }
            catch (SocketException) { return; }
            catch (ObjectDisposedException) { return; }

            float now = Time.realtimeSinceStartup;
            if (now - _lastRequest >= RequestExpiry)
            {
                if (!_capturing) ReleaseCamera();
                return;
            }
            if (!_capturing && now - _lastCapture >= CapturePeriod && FlightGlobals.ActiveVessel != null)
            {
                _lastCapture = now;
                _capturing = true;
                StartCoroutine(CaptureFrame());
            }
        }

        private IEnumerator CaptureFrame()
        {
            yield return new WaitForEndOfFrame();
            try
            {
                if (_ending || _frames == null || Time.realtimeSinceStartup - _lastRequest >= RequestExpiry)
                    yield break;
                Vessel vessel = FlightGlobals.ActiveVessel;
                if (vessel == null || vessel.ReferenceTransform == null || !EnsureCamera())
                    yield break;
                Transform reference = vessel.ReferenceTransform;
                Vector3 center = reference.position;
                Vector3 axis = reference.up.normalized;
                Vector3 right = reference.right.normalized;
                Vector3 offset = _selectedView == 0 ? right * 16f + axis * 4f :
                                 _selectedView == 1 ? -axis * 19f + right * 5f :
                                                      axis * 19f + right * 5f;
                Vector3 cameraPosition = center + offset;
                Vector3 up = _selectedView == 0 ? axis : reference.forward;
                _camera.transform.position = cameraPosition;
                _camera.transform.rotation = Quaternion.LookRotation(center - cameraPosition, up);

                // Render and read pixels on Unity's main thread only. No async GPU callbacks.
                RenderTexture previous = RenderTexture.active;
                try
                {
                    _camera.Render();
                    RenderTexture.active = _target;
                    _readback.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
                    _readback.Apply(false, false);
                    byte[] jpeg = _readback.EncodeToJPG(45);
                    SendFragments(jpeg);
                }
                finally { RenderTexture.active = previous; }
            }
            catch (Exception ex)
            {
                if (!_ending) Debug.LogWarning("[KCS] Camera capture skipped: " + ex.Message);
            }
            finally { _capturing = false; }
        }

        private bool EnsureCamera()
        {
            if (_camera != null && _target != null && _readback != null) return true;
            Camera template = Camera.main;
            if (template == null)
            {
                foreach (Camera candidate in Camera.allCameras)
                    if (candidate != null && candidate.enabled && candidate.targetTexture == null)
                    { template = candidate; break; }
            }
            if (template == null) return false;
            ReleaseCamera();
            try
            {
                _cameraObject = new GameObject("KMC.KCS.IndependentCamera");
                _camera = _cameraObject.AddComponent<Camera>();
                _camera.CopyFrom(template);
                _camera.enabled = false;
                _camera.depth = -99f;
                _camera.fieldOfView = 55f;
                _camera.nearClipPlane = 0.15f;
                _camera.farClipPlane = Mathf.Max(1000f, template.farClipPlane);
                _target = new RenderTexture(Width, Height, 16, RenderTextureFormat.ARGB32);
                if (!_target.Create()) { ReleaseCamera(); return false; }
                _camera.targetTexture = _target;
                _readback = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                return true;
            }
            catch { ReleaseCamera(); throw; }
        }

        private void SendFragments(byte[] jpeg)
        {
            if (jpeg == null || jpeg.Length == 0 || jpeg.Length > 250000 || _frames == null) return;
            int count = (jpeg.Length + ChunkPayload - 1) / ChunkPayload;
            if (count <= 0 || count > 210) return;
            uint id = ++_frameId;
            for (int i = 0; i < count && !_ending; ++i)
            {
                int offset = i * ChunkPayload;
                int size = Math.Min(ChunkPayload, jpeg.Length - offset);
                byte[] packet = new byte[12 + size];
                Buffer.BlockCopy(Magic, 0, packet, 0, 4);
                packet[4] = (byte)(id & 255);
                packet[5] = (byte)((id >> 8) & 255);
                packet[6] = (byte)((id >> 16) & 255);
                packet[7] = (byte)((id >> 24) & 255);
                packet[8] = (byte)i;
                packet[9] = (byte)(i >> 8);
                packet[10] = (byte)count;
                packet[11] = (byte)(count >> 8);
                Buffer.BlockCopy(jpeg, offset, packet, 12, size);
                _frames.Send(packet, packet.Length, _frameTarget);
            }
        }

        private void ReleaseCamera()
        {
            if (_camera != null) _camera.targetTexture = null;
            if (_target != null) { _target.Release(); Destroy(_target); _target = null; }
            if (_readback != null) { Destroy(_readback); _readback = null; }
            if (_cameraObject != null) { Destroy(_cameraObject); _cameraObject = null; }
            _camera = null;
        }

        private void OnSceneLoadRequested(GameScenes scene) { StopService(); }
        private void StopService()
        {
            if (_ending) return;
            _ending = true;
            StopAllCoroutines();
            _capturing = false;
            if (_eventSubscribed) { GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoadRequested); _eventSubscribed = false; }
            if (_requests != null) { _requests.Close(); _requests = null; }
            if (_frames != null) { _frames.Close(); _frames = null; }
            ReleaseCamera();
        }
        private void OnDisable() { StopService(); }
        private void OnDestroy() { StopService(); }
    }
}

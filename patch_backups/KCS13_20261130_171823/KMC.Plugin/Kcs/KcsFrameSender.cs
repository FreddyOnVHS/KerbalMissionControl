using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Net;
using System.Net.Sockets;
using UnityEngine;

namespace KMC.Plugin.Kcs
{
    // KCS 1.2d: optical-direction reversal as a per-camera compatibility adjustment.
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
        private const float CatalogPeriod = 1f;
        private float _lastCatalog = -100f;
        private const int MaxCameras = 32;
        private static readonly byte[] Magic = { (byte)'K', (byte)'C', (byte)'S', (byte)'3' };
        private UdpClient _requests;
        private UdpClient _frames;
        private IPEndPoint _frameTarget;
        private float _lastRequest = -100f;
        private float _lastCapture = -100f;
        private bool _capturing;
        private bool _ending;
        private bool _eventSubscribed;
        private int _selectedView;
        private bool _poseTest;
        private bool _reverseView;
        private short _yawTrim;
        private short _pitchTrim;
        private uint _lastImageHash;
        private readonly List<MountedCamera> _mounted = new List<MountedCamera>();
        private sealed class MountedCamera
        {
            public Part Part;
            public PartModule Module;
            public string Label;
            public uint FlightId;
        }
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
                Debug.Log("[KCS] 1.2d camera optical alignment ready");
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
                    if (!IPAddress.Loopback.Equals(source.Address) || request.Length != 9 ||
                        request[0] != Magic[0] || request[1] != Magic[1] ||
                        request[2] != Magic[2] || request[3] != Magic[3] || (request[4] & 0x3F) >= MaxCameras)
                        continue;
                    _lastRequest = Time.realtimeSinceStartup;
                    _selectedView = request[4] & 0x3F;
                    _reverseView = (request[4] & 0x40) != 0;
                    _poseTest = (request[4] & 0x80) != 0;
                    short yaw = unchecked((short)(request[5] | (request[6] << 8)));
                    short pitch = unchecked((short)(request[7] | (request[8] << 8)));
                    if (yaw < -180 || yaw > 180 || pitch < -90 || pitch > 90) continue;
                    _yawTrim = yaw;
                    _pitchTrim = pitch;
                }
            }
            catch (SocketException) { return; }
            catch (ObjectDisposedException) { return; }

            float now = Time.realtimeSinceStartup;
            if (now - _lastRequest < RequestExpiry && now - _lastCatalog >= CatalogPeriod)
            {
                _lastCatalog = now;
                RefreshCameras();
                SendCatalog();
            }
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
                RefreshCameras();
                if (_selectedView >= _mounted.Count) yield break;
                MountedCamera selected = _mounted[_selectedView];
                if (selected.Part == null || selected.Module == null || selected.Part.vessel != vessel)
                    yield break;
                Transform reference = selected.Part.transform;
                string transformName = FieldString(selected.Module, "cameraTransformName", "");
                if (!string.IsNullOrEmpty(transformName))
                {
                    Transform named = selected.Part.FindModelTransform(transformName);
                    if (named != null) reference = named;
                }
                Vector3 localPosition = FieldVector(selected.Module, "cameraPosition", Vector3.zero);
                Vector3 localForward = FieldVector(selected.Module, "cameraForward", Vector3.forward);
                Vector3 localUp = FieldVector(selected.Module, "cameraUp", Vector3.up);
                if (localForward.sqrMagnitude < 0.001f || localUp.sqrMagnitude < 0.001f ||
                    Vector3.Cross(localForward, localUp).sqrMagnitude < 0.001f) yield break;
                _camera.transform.position = reference.TransformPoint(localPosition);
                // Hullcam's own flight-camera implementation parents the view to the
                // chosen part/model transform, then applies this local orientation.
                // Trim is opt-in and zero by default; it is not a correction to
                // Hullcam's published part axes.
                // Keep the physical part position/axes; an explicit per-camera correction
                // may reverse optical forward without changing the mounting transform.
                // This is a compatibility test, not a replacement for Hullcam's native orientation algorithm.
                Quaternion hullcamLocal = Quaternion.LookRotation(
                    _reverseView ? -localForward : localForward, localUp);
                _camera.transform.rotation = reference.rotation * hullcamLocal;
                _camera.transform.Rotate(_pitchTrim, _yawTrim, 0f, Space.Self);
                // Diagnostic only: rotate the actual render camera 90 degrees around
                // its own up axis. The selected part and normal camera pose stay unchanged.
                // If the video image stays the same, investigate render source/capture.
                bool diagnosticPose = _poseTest;
                if (diagnosticPose) _camera.transform.Rotate(0f, 90f, 0f, Space.Self);
                float fov = FieldFloat(selected.Module, "cameraFoV", 60f);
                float fovMin = FieldFloat(selected.Module, "cameraFoVMin", 5f);
                float fovMax = FieldFloat(selected.Module, "cameraFoVMax", 120f);
                if (fovMin > fovMax) { float swap = fovMin; fovMin = fovMax; fovMax = swap; }
                _camera.fieldOfView = Mathf.Clamp(fov, Mathf.Max(5f, fovMin), Mathf.Min(120f, Mathf.Max(fovMin, fovMax)));
                _camera.nearClipPlane = Mathf.Max(0.025f, FieldFloat(selected.Module, "cameraClip", .1f));
                // Report the camera actually chosen by KSP, not only the WinForms dropdown.
                // Transform data is measured after applying the Hullcam part-module settings.
                // Geometry is sent AFTER rendering, including the actual pose and
                // a checksum of the encoded JPEG. No false claim that selection means
                // the picture differs.

                // Render and read pixels on Unity's main thread only. No async GPU callbacks.
                RenderTexture previous = RenderTexture.active;
                try
                {
                    _camera.Render();
                    RenderTexture.active = _target;
                    _readback.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
                    _readback.Apply(false, false);
                    byte[] jpeg = _readback.EncodeToJPG(45);
                    _lastImageHash = ComputeImageHash(jpeg);
                    SendGeometry(_selectedView, selected, _camera.transform.position,
                        _camera.transform.forward, transformName, diagnosticPose,
                        _lastImageHash, jpeg == null ? 0 : jpeg.Length,
                        _yawTrim, _pitchTrim, _camera.fieldOfView, _reverseView);
                    SendFragments(jpeg, _selectedView);
                }
                finally { RenderTexture.active = previous; }
            }
            catch (Exception ex)
            {
                if (!_ending) Debug.LogWarning("[KCS] Camera capture skipped: " + ex.Message);
            }
            finally { _capturing = false; }
        }

        // No compile-time Hullcam assembly reference. Read public PartModule fields
        // exposed by standard CKAN HullcamVDSContinued; never activate its camera.
        private static object FieldValue(PartModule module, string name)
        {
            if (module == null) return null;
            FieldInfo field = module.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public);
            return field == null ? null : field.GetValue(module);
        }
        private static Vector3 FieldVector(PartModule module, string name, Vector3 fallback)
        {
            object value = FieldValue(module, name);
            return value is Vector3 ? (Vector3)value : fallback;
        }
        private static float FieldFloat(PartModule module, string name, float fallback)
        {
            object value = FieldValue(module, name);
            return value is float ? (float)value : fallback;
        }
        private static string FieldString(PartModule module, string name, string fallback)
        {
            object value = FieldValue(module, name);
            return value as string ?? fallback;
        }
        private void RefreshCameras()
        {
            _mounted.Clear();
            Vessel vessel = FlightGlobals.ActiveVessel;
            if (vessel == null || vessel.parts == null) return;
            foreach (Part part in vessel.parts)
            {
                if (part == null || part.Modules == null) continue;
                foreach (PartModule module in part.Modules)
                {
                    if (module == null || module.moduleName == null ||
                        !module.moduleName.StartsWith("MuMechModuleHullCamera", StringComparison.Ordinal)) continue;
                    if (_mounted.Count >= MaxCameras) return;
                    if (FieldValue(module, "cameraForward") == null) continue;
                    string label = FieldString(module, "cameraName", "");
                    if (string.IsNullOrEmpty(label))
                        label = part.partInfo != null ? part.partInfo.title : "Camera";
                    _mounted.Add(new MountedCamera { Part = part, Module = module,
                        FlightId = part.flightID, Label = label });
                }
            }
            _mounted.Sort(delegate(MountedCamera a, MountedCamera b)
            {
                int result = a.FlightId.CompareTo(b.FlightId);
                return result != 0 ? result : string.CompareOrdinal(a.Label, b.Label);
            });
        }
        private void SendCatalog()
        {
            if (_frames == null || _frameTarget == null) return;
            // KCSL [count] [length, UTF8 name] repeated. 32 entries, each <= 48 bytes.
            List<byte> bytes = new List<byte>(256);
            bytes.Add((byte)'K'); bytes.Add((byte)'C'); bytes.Add((byte)'S'); bytes.Add((byte)'L');
            bytes.Add((byte)_mounted.Count);
            for (int i = 0; i < _mounted.Count; i++)
            {
                string name = (i + 1).ToString("00") + " / " + _mounted[i].Label;
                byte[] label = Encoding.UTF8.GetBytes(name);
                int length = Math.Min(label.Length, 48);
                bytes.Add((byte)length);
                for (int j = 0; j < length; j++) bytes.Add(label[j]);
            }
            byte[] packet = bytes.ToArray();
            try { _frames.Send(packet, packet.Length, _frameTarget); }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        // FNV-1a sample fingerprint. Diagnostic only, NOT image authentication.
        private static uint ComputeImageHash(byte[] data)
        {
            uint hash = 2166136261u;
            if (data == null) return 0;
            unchecked
            {
                for (int i = 0; i < data.Length; i += 37)
                    hash = (hash ^ data[i]) * 16777619u;
            }
            return hash;
        }
        private void SendGeometry(int index, MountedCamera mounted, Vector3 position,
            Vector3 forward, string transformName, bool poseTest, uint imageHash, int bytes,
            short yawTrim, short pitchTrim, float fov, bool reverseView)
        {
            if (_frames == null || _frameTarget == null) return;
            // KCSD: [4 bytes magic] [camera index] [UTF8 diagnostic line].
            // Sent on main thread before a matching image. Local diagnostics only.
            string line = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "KSP CAM {0:00} | {1} | POSE {2} | POS {3:0.0},{4:0.0},{5:0.0} | DIR {6:0.00},{7:0.00},{8:0.00} | IMG {9:X8} / {10}B | XF {11} | TRIM Y{12:+0;-0;0} P{13:+0;-0;0} | FOV {14:0} | OPTIC {15}",
                index + 1, mounted.Label, poseTest ? "TEST+90" : "NORMAL",
                position.x, position.y, position.z,
                forward.x, forward.y, forward.z, imageHash, bytes,
                string.IsNullOrEmpty(transformName) ? "PART" : transformName,
                yawTrim, pitchTrim, fov, reverseView ? "REVERSED" : "NATIVE");
            byte[] detail = Encoding.UTF8.GetBytes(line);
            int size = Math.Min(210, detail.Length);
            byte[] packet = new byte[size + 5];
            packet[0] = (byte)'K'; packet[1] = (byte)'C';
            packet[2] = (byte)'S'; packet[3] = (byte)'D'; packet[4] = (byte)index;
            Buffer.BlockCopy(detail, 0, packet, 5, size);
            try { _frames.Send(packet, packet.Length, _frameTarget); }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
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

        private void SendFragments(byte[] jpeg, int cameraIndex)
        {
            if (jpeg == null || jpeg.Length == 0 || jpeg.Length > 250000 || _frames == null) return;
            int count = (jpeg.Length + ChunkPayload - 1) / ChunkPayload;
            if (count <= 0 || count > 210) return;
            uint id = ++_frameId;
            for (int i = 0; i < count && !_ending; ++i)
            {
                int offset = i * ChunkPayload;
                int size = Math.Min(ChunkPayload, jpeg.Length - offset);
                byte[] packet = new byte[13 + size];
                Buffer.BlockCopy(Magic, 0, packet, 0, 4);
                packet[4] = (byte)(id & 255);
                packet[5] = (byte)((id >> 8) & 255);
                packet[6] = (byte)((id >> 16) & 255);
                packet[7] = (byte)((id >> 24) & 255);
                packet[8] = (byte)i;
                packet[9] = (byte)(i >> 8);
                packet[10] = (byte)count;
                packet[11] = (byte)(count >> 8);
                packet[12] = (byte)cameraIndex; // server-authoritative selected camera
                Buffer.BlockCopy(jpeg, offset, packet, 13, size);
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

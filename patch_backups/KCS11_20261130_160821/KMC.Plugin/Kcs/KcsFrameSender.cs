using System;
using System.Collections;
using System.Net;
using System.Net.Sockets;
using UnityEngine;

namespace KMC.Plugin.Kcs
{
    // KCS 1.0: explicitly opt-in, main-thread-only screen feed for transport verification.
    // No extra Unity cameras are created and no background thread touches Unity objects.
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class KcsFrameSender : MonoBehaviour
    {
        private const int RequestPort = 5060;
        private const int FramePort = 5061;
        private const float CapturePeriod = 1.0f;
        private const float RequestExpiry = 2.5f;
        private UdpClient _requests;
        private UdpClient _frames;
        private IPEndPoint _frameTarget;
        private float _lastRequest = -100f;
        private float _lastCapture = -100f;
        private bool _capturing;
        private bool _ending;
        private static readonly byte[] Magic = { (byte)'K', (byte)'C', (byte)'S', (byte)'1' };

        private void Start()
        {
            try
            {
                _requests = new UdpClient(new IPEndPoint(IPAddress.Loopback, RequestPort));
                _frames = new UdpClient();
                _frameTarget = new IPEndPoint(IPAddress.Loopback, FramePort);
                Debug.Log("[KCS] Local camera transport ready (on demand only)");
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[KCS] Transport unavailable: " + ex.Message);
                CloseSockets();
            }
        }

        private void Update()
        {
            if (_ending || _requests == null || _frames == null) return;
            try
            {
                // Nonblocking receive on Unity's main thread; only localhost requests accepted.
                int checkedCount = 0;
                while (_requests.Available > 0 && checkedCount++ < 8)
                {
                    IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data = _requests.Receive(ref remote);
                    if (remote.Address.Equals(IPAddress.Loopback) && data.Length == 4 &&
                        data[0] == Magic[0] && data[1] == Magic[1] &&
                        data[2] == Magic[2] && data[3] == Magic[3])
                        _lastRequest = Time.realtimeSinceStartup;
                }
            }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { return; }
            float now = Time.realtimeSinceStartup;
            if (!_capturing && now - _lastRequest < RequestExpiry &&
                now - _lastCapture >= CapturePeriod)
            {
                _lastCapture = now;
                StartCoroutine(CaptureAfterFrame());
            }
        }

        private IEnumerator CaptureAfterFrame()
        {
            _capturing = true;
            yield return new WaitForEndOfFrame();
            if (_ending || _frames == null || Time.realtimeSinceStartup - _lastRequest >= RequestExpiry)
            {
                _capturing = false;
                yield break;
            }
            Texture2D full = null;
            Texture2D small = null;
            RenderTexture scaled = null;
            RenderTexture previous = RenderTexture.active;
            try
            {
                // Capture only the main screen. Camera ownership/discovery is a later milestone.
                full = ScreenCapture.CaptureScreenshotAsTexture();
                if (full != null)
                {
                    scaled = RenderTexture.GetTemporary(320, 180, 0, RenderTextureFormat.ARGB32);
                    Graphics.Blit(full, scaled);
                    RenderTexture.active = scaled;
                    small = new Texture2D(320, 180, TextureFormat.RGB24, false);
                    small.ReadPixels(new Rect(0, 0, 320, 180), 0, 0, false);
                    small.Apply(false, false);
                    byte[] jpeg = small.EncodeToJPG(35);
                    if (jpeg.Length > 0 && jpeg.Length < 60000)
                    {
                        byte[] frame = new byte[jpeg.Length + 4];
                        Buffer.BlockCopy(Magic, 0, frame, 0, 4);
                        Buffer.BlockCopy(jpeg, 0, frame, 4, jpeg.Length);
                        _frames.Send(frame, frame.Length, _frameTarget);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[KCS] Frame capture skipped: " + ex.Message);
            }
            finally
            {
                RenderTexture.active = previous;
                if (full != null) Destroy(full);
                if (small != null) Destroy(small);
                if (scaled != null) RenderTexture.ReleaseTemporary(scaled);
                _capturing = false;
            }
        }

        private void CloseSockets()
        {
            if (_requests != null) { _requests.Close(); _requests = null; }
            if (_frames != null) { _frames.Close(); _frames = null; }
        }
        private void OnDisable() { _ending = true; StopAllCoroutines(); CloseSockets(); }
        private void OnDestroy() { _ending = true; StopAllCoroutines(); CloseSockets(); }
    }
}

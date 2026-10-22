using UnityEngine;

namespace Teris3D
{
    /// <summary>
    /// 让相机在任何窗口比例下都框住整块棋盘，并在左右两侧留出 HUD 空间，
    /// 这样竖屏与超宽屏都不会把棋盘裁掉。
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class Teris3DCameraFramer : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("棋盘宽度（格）。")]
        private float _boardWidth = 10f;

        [SerializeField]
        [Tooltip("棋盘高度（格）。")]
        private float _boardHeight = 20f;

        [SerializeField]
        [Tooltip("左右为 HUD 预留的格数（单侧）。")]
        private float _sideMargin = 3.6f;

        [SerializeField]
        [Tooltip("上下留白（格，单侧）。")]
        private float _verticalMargin = 1.6f;

        [SerializeField]
        [Range(0f, 30f)]
        [Tooltip("相机俯视角，用来让方块露出顶面。")]
        private float _pitch = 14f;

        private Camera _camera;
        private int _lastWidth;
        private int _lastHeight;
        private float _lastAspect;

        private void Awake()
        {
            _camera = GetComponent<Camera>();
            Fit();
        }

        private void LateUpdate()
        {
            // 相机可能被渲染到 RenderTexture（截图/录制），此时以相机自身的 aspect 为准。
            if (Screen.width != _lastWidth
                || Screen.height != _lastHeight
                || !Mathf.Approximately(_camera.aspect, _lastAspect))
            {
                Fit();
            }
        }

        private void Fit()
        {
            if (_camera == null)
            {
                _camera = GetComponent<Camera>();
            }

            _lastWidth = Screen.width;
            _lastHeight = Screen.height;
            _lastAspect = _camera.aspect;

            Quaternion rotation = Quaternion.Euler(_pitch, 0f, 0f);
            Vector3 center = new Vector3(_boardWidth * 0.5f, _boardHeight * 0.5f, 0f);
            Vector3 inverseCenter = -(Quaternion.Inverse(rotation) * center);

            float tangent = Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float halfWidthInTangent = tangent * Mathf.Max(_camera.aspect, 0.01f) * 0.92f;
            float halfHeightInTangent = tangent * 0.92f;

            // 俯视后棋盘平面不再正对相机，逐角求所需距离比按平面尺寸估算更准。
            float distance = 1f;
            foreach (Vector3 corner in BoardCorners())
            {
                Vector3 local = Quaternion.Inverse(rotation) * corner + inverseCenter;
                distance = Mathf.Max(distance, Mathf.Abs(local.x) / halfWidthInTangent - local.z);
                distance = Mathf.Max(distance, Mathf.Abs(local.y) / halfHeightInTangent - local.z);
            }

            _camera.transform.rotation = rotation;
            _camera.transform.position = center - rotation * Vector3.forward * distance;
        }

        private Vector3[] BoardCorners()
        {
            float left = -_sideMargin;
            float right = _boardWidth + _sideMargin;
            float bottom = -_verticalMargin;
            float top = _boardHeight + _verticalMargin;
            return new[]
            {
                new Vector3(left, bottom, 0f),
                new Vector3(right, bottom, 0f),
                new Vector3(left, top, 0f),
                new Vector3(right, top, 0f),
            };
        }
    }
}

// ============================================================
// CameraFollow —— 第三人称跟随相机占位（P1C 初始环境场景）
//
// 归属：Gameplay（表现层，见 DEVELOPMENT_STANDARDS §1）
// 职责：
//   1. 跟随目标（玩家的船），右键/中键拖动围绕目标旋转
//   2. 滚轮缩放距离；SmoothDamp 平滑跟随
//   3. 纯表现层占位：无任何逻辑系统依赖；D2 引入 Cinemachine 后替换
//
// 说明：
//   - 输入走新版 Input System（工程 activeInputHandler=Both，向下兼容）
//   - 未指定 Target 时使用临时观察锚点并告警（场景搭建期容错）
// ============================================================

using UnityEngine;
using UnityEngine.InputSystem;

namespace Whalebone.Gameplay
{
    /// <summary>
    /// 第三人称跟随相机占位：围绕目标旋转 + 滚轮缩放 + 平滑跟随。
    /// 场景搭建阶段使用，后续由 Cinemachine 相机接管。
    /// </summary>
    public class CameraFollow : MonoBehaviour
    {
        [Header("目标")]
        [SerializeField] private Transform target;                 // 跟随目标（玩家船）
        [SerializeField] private Vector3 targetOffset = Vector3.up * 1.2f; // 注视点抬高（看向船中部）

        [Header("视角参数")]
        [SerializeField] private float distance = 9f;              // 初始观察距离
        [SerializeField] private float minDistance = 3f;           // 最近
        [SerializeField] private float maxDistance = 25f;          // 最远
        [SerializeField] private float pitch = 18f;                // 初始俯仰角（度）
        [SerializeField] private float rotateSpeed = 90f;          // 拖动旋转速度（度/秒）
        [SerializeField] private float zoomSpeed = 4f;             // 滚轮缩放系数
        [SerializeField] private float smoothTime = 0.12f;         // 位置平滑时间

        private float yaw;                 // 水平角（围绕目标，0 = 目标正后方）
        private Vector3 velocity;          // SmoothDamp 内部状态
        private Transform fallbackTarget;  // 场景资源损坏时的临时观察锚点

        public Transform Target { get => target; set => target = value; }

        private HarborVoyage voyage;
        private bool chase;
        private float orbit;
        private float chaseOffset = 90;
        private bool watching;
        private float quarter;
        private Camera lens;

        // 右侧是交锋页。仅观察仍在视线里的近船，不改变玩家已选的缩放或环视角。
        private bool FrameContact()
        {
            var other = voyage ? voyage.ContactInSight : null;
            if (!other) return false;
            Vector3 own = voyage.transform.position;
            Vector3 line = Vector3.ProjectOnPlane(other.position-own,Vector3.up);
            float range = line.magnitude;
            if (range < .1f || range > 90) return false;
            if (!lens) lens = GetComponent<Camera>();
            if (!lens) return false;
            if (!watching)
                quarter = Vector3.Dot(Vector3.Cross(line,voyage.transform.right),Vector3.up) >= 0 ? 42 : -42;
            // 近身接舷时抬高观察点，使主帆不再遮住另一条船。保留最初选定的舷侧。
            float close = Mathf.SmoothStep(0,1,Mathf.InverseLerp(23,14,range));
            float swing = quarter+Mathf.Sign(quarter)*close*25;
            var rotation = Quaternion.Euler(22+28*close,Mathf.Atan2(line.x,line.z)*Mathf.Rad2Deg+swing,0);
            var right = rotation*Vector3.right;
            float tangent = Mathf.Tan(lens.fieldOfView*.5f*Mathf.Deg2Rad);
            float aspect = Mathf.Max(1f,lens.aspect);
            float depth = range*.38f+close*4+Mathf.Max(10f/tangent,(9f+range*.22f)/(aspect*tangent*.58f));
            Vector3 center = (own+other.position)*.5f+Vector3.up*(6-2*close);
            float panel = Mathf.Min(.42f,750f/(1080f*aspect));
            Vector3 point = center-rotation*Vector3.forward*depth+right*(panel*tangent*aspect*depth);
            transform.SetPositionAndRotation(point,rotation);
            watching = true;
            return true;
        }

        /// <summary>切换步行或舵位镜头，船艏对应灰盒根的右向。</summary>
        public void Focus(Transform anchor, bool steering)
        {
            target = anchor;
            chase = steering;
            chaseOffset = 90;
            orbit = 0;
            yaw = steering ? anchor.eulerAngles.y + 90 : anchor.eulerAngles.y;
            // 驾驶时让整根桅杆落在 HUD 与底部操作栏之间，步行时回到肩部。
            bool large = steering && Whalebone.Systems.Save.GameState.CurrentShip?.ShipTypeId == "sloop";
            targetOffset = Vector3.up * (large ? 6.8f : steering ? 2.72f : 1.2f);
            pitch = steering ? 16 : 17;
            distance = large ? 22f : steering ? 11.8f : 4.6f;
            velocity = Vector3.zero;
            transform.position = DesiredPosition();
            ApplyLookRotation();
        }

        /// <summary>小艇沿 +Z 前进，船长背向艇艏。略高的跟拍角度兼顾桨叶与靠岸距离。</summary>
        internal void FocusSkiff(Transform anchor)
        {
            target = anchor;
            chase = true;
            chaseOffset = orbit = 0;
            yaw = anchor.eulerAngles.y;
            targetOffset = Vector3.up*.58f;
            pitch = 28;
            distance = 5.45f;
            velocity = Vector3.zero;
            transform.position = DesiredPosition();
            ApplyLookRotation();
        }

        private void Awake()
        {
            // 场景 YAML 或失效 Prefab 可能留下近似但未归一化的旋转；URP 会在相机裁剪阶段直接报错。
            transform.rotation = NormalizeRotation(transform.rotation);
        }

        private void Start()
        {
            voyage = FindFirstObjectByType<HarborVoyage>();
            if (target == null)
            {
                // 占位场景约定：自动绑定名为 ph_ship_fishing 的对象（场景内组件无需序列化引用实例）
                var ship = GameObject.Find("FishingBoat") ?? GameObject.Find("ph_ship_fishing");
                if (ship != null) target = ship.transform;
            }
            if (target == null)
            {
                // 允许玩家继续检查相机输入，同时明确报告场景资产问题；资源修复后会自动使用真实船只。
                var fallback = new GameObject("CameraTarget_Fallback");
                fallback.hideFlags = HideFlags.HideAndDontSave;
                fallback.transform.position = Vector3.zero;
                fallbackTarget = fallback.transform;
                target = fallbackTarget;
                Debug.LogError("[CameraFollow] 找不到玩家船 FishingBoat，当前使用临时观察锚点。请检查场景引用及船只资源。");
            }
            // 初始摆位：目标后上方，避免启动瞬间跳变
            ApplyPosition();
            ApplyLookRotation();
        }

        private void OnDestroy()
        {
            if (fallbackTarget != null)
                Destroy(fallbackTarget.gameObject);
        }

        private void LateUpdate()
        {
            if (target == null) return;
            if (Time.timeScale <= 0) return;
            // 失焦或对话锁定的是镜头输入，船体仍会移动，跟随不能停在海上。
            if (!HarborVoyage.InputBlocked && !(voyage && voyage.CapturingInput)) HandleInput();
            if (chase) yaw = target.eulerAngles.y + chaseOffset + orbit;
            if (FrameContact()) return;
            if (watching)
            {
                watching = false;
                velocity = Vector3.zero;
                transform.position = DesiredPosition();
            }
            else ApplyPosition();
            ApplyLookRotation();
        }

        private void ApplyLookRotation()
        {
            // forward 永远 normalized；接近竖直时切换 worldUp，避免 LookRotation 退化。
            Vector3 forward = target.position + targetOffset - transform.position;
            if (forward.sqrMagnitude < 0.0001f) return;
            Vector3 fwd = forward.normalized;
            Vector3 up = Vector3.up;
            if (Mathf.Abs(Vector3.Dot(fwd, up)) > 0.999f)
            {
                Vector3 alt = Vector3.Cross(fwd, Vector3.forward);
                if (alt.sqrMagnitude < 0.01f) alt = Vector3.Cross(fwd, Vector3.right);
                up = alt.normalized;
            }
            transform.rotation = NormalizeRotation(Quaternion.LookRotation(fwd, up));
        }

        private static Quaternion NormalizeRotation(Quaternion value)
        {
            float lengthSquared = value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w;
            if (float.IsNaN(lengthSquared) || float.IsInfinity(lengthSquared) || lengthSquared < 0.000001f)
                return Quaternion.identity;

            float inverseLength = 1f / Mathf.Sqrt(lengthSquared);
            return new Quaternion(
                value.x * inverseLength,
                value.y * inverseLength,
                value.z * inverseLength,
                value.w * inverseLength);
        }

        /// <summary>读取输入：右键/中键拖动旋转，滚轮缩放。</summary>
        private void HandleInput()
        {
            var mouse = Mouse.current;
            if (mouse == null) return; // 无鼠标设备（纯触屏/手柄环境）时保持静止

            if (mouse.rightButton.isPressed || mouse.middleButton.isPressed)
            {
                Vector2 delta = mouse.delta.ReadValue();
                // 输入系统报告本帧累计像素，不随帧间隔再缩放。
                float sensitivity = rotateSpeed / 600f;
                if (chase) orbit += delta.x * sensitivity;
                else yaw += delta.x * sensitivity;
                pitch -= delta.y * sensitivity;
            }
            pitch = Mathf.Clamp(pitch, 5f, 80f);

            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.0001f)
            {
                // 鼠标滚轮是事件增量，不是每秒速度；不乘 Time.deltaTime，避免缩放几乎无感。
                // 不同鼠标的滚轮单位不同，0.01f 将常见的 120/格与触控板小增量统一到可用范围。
                distance = Mathf.Clamp(distance - scroll * zoomSpeed * 0.01f, minDistance, maxDistance);
            }
        }

        /// <summary>球坐标计算目标位置并平滑移动。</summary>
        private void ApplyPosition()
        {
            var point = Vector3.SmoothDamp(transform.position, DesiredPosition(), ref velocity, smoothTime);
            var center = target.position + targetOffset;
            var offset = point - center;
            if (offset.sqrMagnitude > .01f && Physics.SphereCast(center, .15f, offset.normalized, out var hit,
                offset.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                point = center + offset.normalized * Mathf.Max(.15f, hit.distance - .04f);
            transform.position = point;
        }

        private Vector3 DesiredPosition()
        {
            var center = target.position + targetOffset;
            var offset = Quaternion.Euler(pitch, yaw, 0f) * Vector3.back;
            float length = distance;
            if (Physics.SphereCast(center, .18f, offset, out var hit, distance, Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore))
                length = Mathf.Max(.6f, hit.distance - .08f);
            return center + offset * length;
        }
    }
}

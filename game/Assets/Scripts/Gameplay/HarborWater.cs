using UnityEngine;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Ecology;

namespace Whalebone.Gameplay
{
    /// <summary>港口水面试验。复用船只采样的物理帧，只更新运行时网格和材质。</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class HarborWater : MonoBehaviour
    {
        /// <summary>场景显式引用，防止打包时删掉只在运行时创建的着色器。</summary>
        public Shader WaterShader;

        private const int Radius = 36;
        private const int Width = Radius * 2 + 1;
        private const float Step = .2f;
        private readonly float[] _axis = new float[Width];
        private readonly Vector3[] _vertices = new Vector3[Width * Width];
        private readonly Vector3[] _normals = new Vector3[Width * Width];
        private MeshFilter _filter;
        private MeshRenderer _renderer;
        private Mesh _originalMesh;
        private Material _originalMaterial;
        private Mesh _mesh;
        private Material _material;
        private Texture2D _ripples;
        private long _lastTick = -1;
        private int _lastSeed;
        private WeatherModel _lastModel;
        private Vector2 _lastCenter;
        private SeaSampler _lastSampler;

        /// <summary>由船体驱动在 LateUpdate 提交同一份天气和船位。速度单位米每秒。</summary>
        public void RenderFrame(WeatherFrame frame, SeaSampler sea, Vector3 boatPosition, Vector3 forward, float speed)
        {
            if (!isActiveAndEnabled || !WaterShader || sea == null) return;
            if (!_mesh) CreateSurface();
            // 将内圈锁到世界格点，船移动时近处采样点不随之平移。
            var center = new Vector2(Mathf.Round(boatPosition.x / Step), Mathf.Round(boatPosition.z / Step)) * Step;
            if (frame.Tick != _lastTick || frame.Seed != _lastSeed || frame.Model != _lastModel || center != _lastCenter || sea != _lastSampler)
            {
                UpdateSurface(sea, frame, center);
                _lastTick = frame.Tick;
                _lastSeed = frame.Seed;
                _lastModel = frame.Model;
                _lastCenter = center;
                _lastSampler = sea;
            }

            // 着色器只用整数个周期的纹理偏移，长航程回绕时保持连续，暂停时冻结。
            const int period = WeatherClock.TicksPerSecond * 256;
            float phase = (frame.Tick % period) / (float)period;
            _material.SetVector("_SeaState", new Vector4(phase, (float)frame.WindSpeed,
                (float)frame.Rain, (float)frame.Daylight));
            var heading = new Vector2(forward.x, forward.z).normalized;
            if (speed < 0) heading = -heading;
            _material.SetVector("_Boat", new Vector4(boatPosition.x, boatPosition.z, heading.x, heading.y));
            _material.SetFloat("_Speed", Mathf.Abs(speed));
            _material.SetVector("_MarineFog", new Vector4((float)frame.Fog, (float)frame.Visibility,
                (float)frame.CloudCover, 0));
        }

        private readonly Vector4[] washes=new Vector4[8];
        private readonly Vector4[] life=new Vector4[8];
        private int washCount;

        internal void SurfaceContacts(AnimalPose[] poses,int count)
        {
            if (!_material) return;
            int n=0;
            for (int i=0;i<count && n<washes.Length;i++)
            {
                ref readonly var p=ref poses[i];
                if (p.Medium!=AnimalMedium.Water) continue;
                float length=(float)p.Length;
                float width=p.Kind==AnimalKind.Humpback ? .13f : .095f;
                float relative=(float)(p.SurfaceOffset/length);
                float strength=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-width*1.42f,-.025f,relative));
                // When airborne, the animal leaves only faint turbulence behind it.
                strength *= 1f-.76f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.02f,.14f,relative));
                if (p.Kind==AnimalKind.ReefShark) strength*=.52f;
                if (strength<.02f) continue;
                float heading=(float)p.Heading*Mathf.Deg2Rad;
                washes[n]=new Vector4((float)p.X,(float)p.Z,Mathf.Sin(heading),Mathf.Cos(heading));
                life[n++]=new Vector4(1f/length,strength,length*length*1.9f,width);
            }
            if (n==0 && washCount==0) return;
            washCount=n;
            _material.SetFloat("_WashCount",n);
            if (n==0) return;
            _material.SetVectorArray("_Wash",washes);
            _material.SetVectorArray("_WakeLife",life);
        }

        private void CreateSurface()
        {
            _filter = GetComponent<MeshFilter>();
            _renderer = GetComponent<MeshRenderer>();
            _originalMesh = _filter.sharedMesh;
            _originalMaterial = _renderer.sharedMaterial;
            _mesh = new Mesh { name = "Harbor waves", hideFlags = HideFlags.DontSave };
            _mesh.MarkDynamic();
            _ripples = MakeRipples();
            _material = new Material(WaterShader) { hideFlags = HideFlags.DontSave };
            _material.SetTexture("_Ripples", _ripples);
            // 着色器与碰撞/泊位使用同一地理表，示意浅水带不作为测深值。
            foreach (var island in IslandChart.All)
                _material.SetVector("_Coast_" + island.Id, new Vector4((float)island.CenterX,
                    (float)island.CenterZ, (float)island.RadiusX, (float)island.RadiusZ));

            // 单一连续网格，不用不同细分等级之间的接缝拼片。末圈超过港口相机的远平面。
            float extent = 0, stride = Step;
            for (int i = 1; i <= Radius; i++)
            {
                if (i > 22) stride *= 1.32f;
                extent += stride;
                float offset = i == Radius ? 760f : extent;
                _axis[Radius + i] = offset;
                _axis[Radius - i] = -offset;
            }
            int[] triangles = new int[(Width - 1) * (Width - 1) * 6];
            int index = 0;
            for (int z = 0; z < Width - 1; z++)
            for (int x = 0; x < Width - 1; x++)
            {
                int a = z * Width + x;
                triangles[index++] = a;
                triangles[index++] = a + Width;
                triangles[index++] = a + 1;
                triangles[index++] = a + 1;
                triangles[index++] = a + Width;
                triangles[index++] = a + Width + 1;
            }
            _mesh.vertices = _vertices;
            _mesh.triangles = triangles;
            _filter.sharedMesh = _mesh;
            _renderer.sharedMaterial = _material;
        }

        private void UpdateSurface(SeaSampler sea, WeatherFrame frame, Vector2 center)
        {
            var local = transform.worldToLocalMatrix;
            for (int row = 0; row < Width; row++)
            for (int col = 0; col < Width; col++)
            {
                int i = row * Width + col;
                float dx = _axis[col], dz = _axis[row];
                float x = center.x + dx, z = center.y + dz;
                float y = (float)(SeaSampler.MeanLevel + frame.Tide);
                Vector3 n = Vector3.up;
                // 超出近场后逐步压平稀疏三角形，远处的细浪只参与着色。
                float radiusSquared = dx * dx + dz * dz;
                if (radiusSquared < 18f * 18f)
                {
                    var sample = sea.Sample(x, z, frame);
                    float w = Mathf.SmoothStep(1, 0, (radiusSquared - 36f) / (324f - 36f));
                    y += ((float)sample.Height - y) * w;
                    n = Vector3.LerpUnclamped(n, new Vector3((float)sample.NormalX, (float)sample.NormalY,
                        (float)sample.NormalZ), w);
                }
                _vertices[i] = local.MultiplyPoint3x4(new Vector3(x, y, z));
                // 着色器直接按世界法线读取，避免旧海面 120:1 的非均匀缩放改变斜率。
                _normals[i] = n;
            }
            _mesh.vertices = _vertices;
            _mesh.normals = _normals;
            _mesh.RecalculateBounds();
        }

        // 无外部贴图依赖。生成可平铺高度与中心差分坡度，Mipmap 过滤远处细纹。
        private static Texture2D MakeRipples()
        {
            const int size = 128;
            float[] field = new float[size * size];
            var random = new System.Random(1675);
            float weight = .52f;
            for (int count = 4; count <= 32; count *= 2)
            {
                float[] knots = new float[count * count];
                for (int i = 0; i < knots.Length; i++) knots[i] = (float)random.NextDouble();
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = x * count / (float)size, v = y * count / (float)size;
                    int x0 = (int)u, x1 = (x0 + 1) % count;
                    int y0 = (int)v * count, y1 = ((int)v + 1) % count * count;
                    float fx = Mathf.SmoothStep(0, 1, u - x0);
                    float a = Mathf.LerpUnclamped(knots[y0 + x0], knots[y0 + x1], fx);
                    float b = Mathf.LerpUnclamped(knots[y1 + x0], knots[y1 + x1], fx);
                    field[y * size + x] += weight * Mathf.SmoothStep(a, b, v - (int)v);
                }
                weight *= .5f;
            }
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int i = y * size + x;
                float dx = field[y * size + (x + 1) % size] - field[y * size + (x + size - 1) % size];
                float dy = field[(i + size) % field.Length] - field[(i + field.Length - size) % field.Length];
                pixels[i] = new Color(.5f - dx * 3f, .5f - dy * 3f, field[i], (float)random.NextDouble());
            }
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
            {
                wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4,
                hideFlags = HideFlags.DontSave, name = "Harbor ripples"
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        private void OnDisable()
        {
            if (!_mesh) return;
            if (_filter && _filter.sharedMesh == _mesh) _filter.sharedMesh = _originalMesh;
            if (_renderer && _renderer.sharedMaterial == _material) _renderer.sharedMaterial = _originalMaterial;
            Destroy(_material);
            Destroy(_ripples);
            Destroy(_mesh);
            _mesh = null;
            _lastSampler = null;
        }
    }
}

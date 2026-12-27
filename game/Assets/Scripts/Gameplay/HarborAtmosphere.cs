using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Whalebone.Systems.Navigation;

namespace Whalebone.Gameplay
{
    /// <summary>只消费同一物理帧的天候和日照，不推进时钟，不写入源材质。</summary>
    [DisallowMultipleComponent]
    public sealed class HarborAtmosphere : MonoBehaviour
    {
        /// <summary>由港口场景显式引用，防止独立包剔除透明降雨着色器。</summary>
        public Shader RainShader;
        internal Transform TavernRoof { get; set; }

        private const int RainCount = 6144;
        private Material sourceSky, sky, rain;
        private GameObject rainObject;
        private Mesh drops;
        private Light originalSun, lamp;
        private Quaternion originalRotation;
        private Color originalLightColor, originalAmbient, originalFog;
        private float originalIntensity, originalDensity, originalShadow;
        private AmbientMode ambientMode;
        private FogMode fogMode;
        private bool fogEnabled, bound;
        private long lastTick = -1;
        private int lastSeed;
        private WeatherModel lastModel;

        /// <summary>船体在 LateUpdate 提交天气帧。预览、暂停与读档共用绝对时间。</summary>
        internal void RenderFrame(WeatherFrame frame, Light sunlight, Camera camera)
        {
            if (!isActiveAndEnabled || !sunlight || !camera || frame.Visibility <= 0) return;
            if (!bound) Bind(sunlight);
            bool raining = frame.Rain > .001 && RainShader;
            if (raining && !rainObject) CreateRain();
            if (rainObject)
            {
                if (rainObject.activeSelf != raining) rainObject.SetActive(raining);
                if (raining) rainObject.transform.position = camera.transform.position;
            }
            if (lastTick == frame.Tick && lastSeed == frame.Seed && lastModel == frame.Model) return;
            lastModel = frame.Model;
            lastTick = frame.Tick;
            lastSeed = frame.Seed;

            // 东升西落，午时略偏南。夜间以反向的冷色月光保留地平线和人物轮廓。
            float angle = ((float)frame.Hour - 6f) * Mathf.PI / 12f;
            float elevation = Mathf.Sin(angle);
            var sun = new Vector3(Mathf.Cos(angle), .951057f * elevation, -.309017f * elevation);
            float day = Mathf.Sqrt((float)frame.Daylight);
            float twilight = 1f - Mathf.SmoothStep(0, 1, Mathf.Abs(elevation) / .29f);
            float wet = (float)frame.Rain;
            float clouds = frame.Model == WeatherModel.Legacy ? 0f : (float)frame.CloudCover;
            float mist = (float)frame.Fog;
            float shade = Mathf.Max(wet, Mathf.Max(clouds * .63f, mist * .92f));
            float wind = (float)frame.WindSpeed;
            bool night = elevation < 0;
            // 从太阳落到地平线下开始，冷色散射按高度连续增加，保留天气对方向光的遮蔽。
            float lunar = Mathf.SmoothStep(0, 1, -elevation / .4f);
            lamp.transform.rotation = Quaternion.LookRotation(night ? sun : -sun);
            lamp.color = night ? new Color(.62f, .79f, 1f)
                : Color.Lerp(new Color(1f, .96f, .88f), new Color(1f, .55f, .29f), twilight);
            float direct = night ? .31f * Mathf.Sqrt(-elevation) : .685f * day;
            lamp.intensity = direct * (1f - shade * Mathf.Lerp(.84f, .60f, lunar));
            lamp.shadowStrength = Mathf.Lerp(night ? .47f : .81f, .18f, shade);

            var ambient = Color.Lerp(new Color(.188f, .254f, .349f), new Color(.40f, .47f, .54f), day);
            ambient = Color.Lerp(ambient, new Color(.417f, .393f, .471f), twilight * .75f);
            var fill = Color.Lerp(ambient, new Color(.417f, .499f, .586f) * (.48f + .52f * day), shade);
            // 云下仍有漫射天光。木板、船服与树下阴影不能只依赖逐渐被遮住的月光。
            var bounced = Color.Lerp(new Color(.338f, .426f, .54f), new Color(.335f, .434f, .538f), wet);
            RenderSettings.ambientLight = Color.Lerp(fill, bounced, lunar);
            var haze = Color.Lerp(new Color(.121f, .196f, .31f), new Color(.75f, .858f, .938f), day);
            haze = Color.Lerp(haze, new Color(.96f, .578f, .351f), twilight * .8f);
            haze = Color.Lerp(haze, new Color(.51f, .60f, .67f) * (.26f + .74f * day), wet);
            haze = Color.Lerp(haze, Color.Lerp(new Color(.18f, .272f, .402f),
                new Color(.178f, .242f, .30f), wet), lunar);
            haze = Color.Lerp(haze, Color.Lerp(new Color(.18f, .24f, .31f),
                new Color(.67f, .735f, .752f), day), mist);
            RenderSettings.fogColor = haze;
            // 以目标能见距离处只剩约 2% 对比度为准。水面远景由自己的着色器处理。
            RenderSettings.fogDensity = 3.912f / (float)frame.Visibility;

            float seed = (frame.Seed & 65535) / 65536f;
            if (sky)
            {
                const int period = 80 * WeatherClock.TicksPerSecond;
                float age = (float)(frame.Tick % period) / period;
                sky.SetVector("_Weather", new Vector4(Mathf.Pow(day, .82f), wet, age, wind));
                sky.SetVector("_SunVector", sun);
                sky.SetVector("_MarineSky", new Vector4(clouds, mist, 0, 0));
                sky.SetVector("_Drift", new Vector4((float)frame.WindEast, (float)frame.WindNorth,
                    seed, (float)frame.Hour / 24f));
                sky.SetVector("_Horizon", new Vector4(haze.r, haze.g, haze.b, twilight));
            }
            if (raining)
            {
                // 每 12 秒重合一次。三种落速、风偏和密度按粒子的固定种子分布。
                const int period = 12 * WeatherClock.TicksPerSecond;
                rain.SetVector("_Flow", new Vector4((float)frame.WindEast, (float)frame.WindNorth,
                    (float)(frame.Tick % period) / period, seed));
                bool shield = TavernRoof && TavernRoof.gameObject.activeInHierarchy;
                if (shield) rain.SetMatrix("_TavernSpace", TavernRoof.worldToLocalMatrix);
                rain.SetVector("_Shower", new Vector4(wet, day, camera.nearClipPlane, shield ? 1f : 0f));
            }
        }

        private void Bind(Light sunlight)
        {
            sourceSky = RenderSettings.skybox;
            originalSun = RenderSettings.sun;
            originalAmbient = RenderSettings.ambientLight;
            ambientMode = RenderSettings.ambientMode;
            originalFog = RenderSettings.fogColor;
            originalDensity = RenderSettings.fogDensity;
            fogMode = RenderSettings.fogMode;
            fogEnabled = RenderSettings.fog;
            lamp = sunlight;
            originalRotation = lamp.transform.rotation;
            originalLightColor = lamp.color;
            originalIntensity = lamp.intensity;
            originalShadow = lamp.shadowStrength;
            if (sourceSky && sourceSky.HasProperty("_Weather"))
            {
                sky = new Material(sourceSky) { hideFlags = HideFlags.DontSave };
                RenderSettings.skybox = sky;
            }
            RenderSettings.sun = lamp;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Exponential;
            bound = true;
        }

        private void CreateRain()
        {
            // 每个四边形的四个顶点共享一个世界格点种子，显卡按视线展开，避免每帧更新数组。
            var vertices = new Vector3[RainCount * 4];
            var corners = new Vector2[vertices.Length];
            var indices = new int[RainCount * 6];
            var random = new System.Random(1675);
            for (int i = 0; i < RainCount; ++i)
            {
                int v = 4 * i;
                int f = 6 * i;
                var cell = new Vector3((float)random.NextDouble(), (float)random.NextDouble(),
                    (float)random.NextDouble());
                vertices[v] = vertices[v+1] = vertices[v+2] = vertices[v+3] = cell;
                corners[v] = new Vector2(-1, 0);
                corners[v+1] = new Vector2(1, 0);
                corners[v+2] = new Vector2(1, 1);
                corners[v+3] = new Vector2(-1, 1);
                indices[f] = indices[f+3] = v;
                indices[f+1] = v+1;
                indices[f+2] = indices[f+4] = v+2;
                indices[f+5] = v+3;
            }
            drops = new Mesh { name = "Harbor rainfall", hideFlags = HideFlags.DontSave };
            drops.vertices = vertices;
            drops.uv = corners;
            drops.triangles = indices;
            drops.bounds = new Bounds(Vector3.zero, Vector3.one * 88);
            drops.UploadMeshData(true);
            rain = new Material(RainShader) { hideFlags = HideFlags.DontSave };
            rainObject = new GameObject("Harbor rain") { hideFlags = HideFlags.DontSave };
            rainObject.transform.SetParent(transform, false);
            rainObject.AddComponent<MeshFilter>().sharedMesh = drops;
            var renderer = rainObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = rain;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        }

        private void OnDisable()
        {
            if (!bound) return;
            if (lamp)
            {
                lamp.transform.rotation = originalRotation;
                lamp.color = originalLightColor;
                lamp.intensity = originalIntensity;
                lamp.shadowStrength = originalShadow;
            }
            // 场景卸载可能晚于下一场的激活，此时不能把港口设置写回新场景。
            if (gameObject.scene == SceneManager.GetActiveScene() && RenderSettings.sun == lamp)
            {
                if (RenderSettings.skybox == sky) RenderSettings.skybox = sourceSky;
                RenderSettings.sun = originalSun;
                RenderSettings.ambientLight = originalAmbient;
                RenderSettings.ambientMode = ambientMode;
                RenderSettings.fogColor = originalFog;
                RenderSettings.fogDensity = originalDensity;
                RenderSettings.fogMode = fogMode;
                RenderSettings.fog = fogEnabled;
            }
            if (rainObject) { rainObject.SetActive(false); Destroy(rainObject); }
            if (rain) Destroy(rain);
            if (drops) Destroy(drops);
            if (sky) Destroy(sky);
            rainObject = null;
            sky = null;
            bound = false;
            lastTick = -1;
        }
    }
}

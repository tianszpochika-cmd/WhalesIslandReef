using UnityEngine;
using UnityEngine.SceneManagement;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;

namespace Whalebone.Gameplay
{
    /// <summary>常驻音频总线。只读实际动作与环境，既不参与结算也不占用物理时钟。</summary>
    [DisallowMultipleComponent]
    public sealed class HarborAudio : MonoBehaviour
    {
        [SerializeField] private AudioClip music;
        [SerializeField] private AudioClip firebed, pour;
        [SerializeField] private AudioClip sea, wind, rain, harbor;
        [SerializeField] private AudioClip sailSnap, rope, creak, drop, weigh, thunder, click;
        [SerializeField] private AudioClip[] steps;

        private AudioSource theme, surf, breeze, shower, quay, controls, hull, boots, thunderRoll;
        private bool ready, inWorld, sampled, anchored;
        private float sfx, score, shoreGain, windGain, rainGain, seaGain;
        private double sail;
        private long lastFlap, lastCreak, nextThunder;
        private int stepIndex;
        private float lastWalk = -1;
        private HarborWalker walker;

        internal static HarborAudio Active()
        {
            foreach (var bus in FindObjectsByType<HarborAudio>(FindObjectsSortMode.None))
                if (bus.ready) return bus;
            return null;
        }

        private void Awake()
        {
            if (Active()) { Destroy(gameObject); return; }
            ready = true;
            var entry = gameObject.scene;
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += Enter;
            theme = Source("Music", music);
            surf = Source("Sea", sea);
            breeze = Source("Wind", wind);
            shower = Source("Rain", rain);
            quay = Source("Harbor", harbor);
            controls = Source("Interface");
            hull = Source("Vessel", null, .7f);
            boots = Source("Footsteps", null, .65f);
            thunderRoll = Source("Thunder");
            UpdateLevels();
            // 独立包冷启动可能已经分发首个加载事件，先按原场景正确初始化音床。
            ResetScene(entry);
        }

        private AudioSource Source(string label, AudioClip loop = null, float spatial = 0)
        {
            var node = new GameObject(label);
            node.transform.SetParent(transform, false);
            var output = node.AddComponent<AudioSource>();
            output.playOnAwake = false;
            output.volume = 0;
            output.spatialBlend = spatial;
            output.dopplerLevel = 0;
            output.minDistance = 3.5f;
            output.maxDistance = 40f;
            if (loop)
            {
                output.clip = loop;
                output.loop = true;
                output.Play();
            }
            return output;
        }

        private void Enter(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single) ResetScene(scene);
        }

        private void ResetScene(Scene scene)
        {
            Unbind();
            inWorld = scene.name == "InitialHarbor";
            sampled = false;
            seaGain = inWorld ? .47f : .16f;
            shoreGain = inWorld ? .78f : 0;
            windGain = rainGain = 0;
            hull.Stop();
            boots.Stop();
            thunderRoll.Stop();
        }

        internal void Follow(HarborWalker captain)
        {
            Unbind();
            walker = captain;
            walker.WoodStep += Footstep;
        }

        /// <summary>仅为本场景实际点燃的篝火建空间声源，离开声程后停止，不留在常驻总线上。</summary>
        internal AudioSource Hearth(GameObject emitter)
        {
            if (!firebed) return null;
            var crackle = emitter.AddComponent<AudioSource>();
            crackle.playOnAwake = false;
            crackle.loop = true;
            crackle.clip = firebed;
            crackle.volume = 0;
            crackle.spatialBlend = .86f;
            crackle.dopplerLevel = 0;
            crackle.rolloffMode = AudioRolloffMode.Linear;
            crackle.minDistance = 2;
            crackle.maxDistance = 14;
            return crackle;
        }

        internal void Refill() => Play(controls, pour, .52f);

        private void Unbind()
        {
            if (walker) walker.WoodStep -= Footstep;
            walker = null;
        }

        private void Footstep(Vector3 position)
        {
            if (steps == null || steps.Length == 0 || Time.timeScale <= 0) return;
            if (Time.time - lastWalk < .12f) return;
            lastWalk = Time.time;
            boots.transform.position = position + Vector3.up * .1f;
            Play(boots, steps[stepIndex % steps.Length], .75f);
            stepIndex++;
        }

        internal void UpdateLevels()
        {
            sfx = SettingsStore.SfxVolume;
            score = SettingsStore.MusicVolume;
            controls.volume = sfx;
        }

        internal void Click() => Play(controls, click, .92f);

        private static void Play(AudioSource source, AudioClip cue, float gain)
        {
            if (cue && source.volume > .0001f) source.PlayOneShot(cue, gain);
        }

        internal void RenderFrame(WeatherFrame weather, FishingBoat vessel, Vector3 berth, Vector3 location)
        {
            hull.transform.position = location;
            seaGain = Mathf.Clamp(.43f + .06f * (float)vessel.Speed + .018f * (float)weather.WindSpeed, .4f, .87f);
            windGain = Mathf.Clamp01((float)weather.WindSpeed / 15f) * .82f;
            rainGain = .60f * (float)weather.Rain;
            shoreGain = .83f * (1 - Mathf.SmoothStep(0, 1, Vector3.Distance(location, berth) / 31));
            if (!sampled)
            {
                // 读档只建立比较基线。重返港口不重放上次的锚或帆动作。
                lastCreak = weather.Tick;
                lastFlap = weather.Tick - 100;
                nextThunder = weather.Tick + 400;
                sampled = true;
            }
            else if (Time.timeScale > 0)
            {
                if (anchored != vessel.IsAnchored) Play(hull, vessel.IsAnchored ? drop : weigh, .69f);
                if (System.Math.Abs(vessel.Sail - sail) > .0001 && weather.Tick - lastFlap >= 66)
                {
                    Play(hull, vessel.Sail > sail ? sailSnap : rope, .74f);
                    lastFlap = weather.Tick;
                }
                if (weather.Tick - lastCreak >= 330 + (weather.Seed & 127))
                {
                    Play(hull, creak, .45f + .4f * windGain);
                    lastCreak = weather.Tick;
                }
                if (weather.Rain > .88 && weather.Tick >= nextThunder)
                {
                    Play(thunderRoll, thunder, .59f);
                    nextThunder = weather.Tick + 1050 + ((weather.Tick ^ weather.Seed) & 511);
                }
            }
            anchored = vessel.IsAnchored;
            sail = vessel.Sail;
        }

        private void Update()
        {
            if (!ready) return;
            float blend = 1 - Mathf.Exp(-Time.unscaledDeltaTime * 6);
            float world = sfx * (Time.timeScale > 0 ? 1 : .18f);
            theme.volume = Mathf.Lerp(theme.volume, score * (inWorld ? .28f : .68f), blend);
            surf.volume = Mathf.Lerp(surf.volume, world * seaGain, blend);
            breeze.volume = Mathf.Lerp(breeze.volume, world * windGain, blend);
            shower.volume = Mathf.Lerp(shower.volume, world * rainGain, blend);
            quay.volume = Mathf.Lerp(quay.volume, world * shoreGain, blend);
            hull.volume = boots.volume = thunderRoll.volume = world;
        }

        private void OnDestroy()
        {
            if (!ready) return;
            Unbind();
            ready = false;
            SceneManager.sceneLoaded -= Enter;
        }
    }
}

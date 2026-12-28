using UnityEngine;

namespace InThisTown.Runtime
{
    /// <summary>
    /// Generates punchy synthesized ballistic gunfire, mechanical bolt/shell clinks,
    /// drone charge warnings, plasma impacts, and UI feedback at runtime.
    /// </summary>
    public sealed class ProceduralAudioSynth : MonoBehaviour
    {
        private AudioSource _source;
        private AudioClip _smgClip;
        private AudioClip _pistolClip;
        private AudioClip _hitClip;
        private AudioClip _headshotClip;
        private AudioClip _reloadClip;
        private AudioClip _ammoClip;
        private AudioClip _hurtClip;
        private AudioClip _victoryClip;
        private AudioClip _clickClip;
        private AudioClip _droneChargeClip;
        private AudioClip _droneShotClip;
        private AudioClip _droneExplodeClip;

        private void Awake()
        {
            _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 0f;

            _smgClip = CreateGunshotClip("SmgShot", 0.085f, 440f, 95f, 0.54f, 0.44f);
            _pistolClip = CreateGunshotClip("PistolShot", 0.135f, 340f, 65f, 0.72f, 0.52f);
            _hitClip = CreateToneClip("HitTick", 0.048f, 1520f, 1020f, 0.44f);
            _headshotClip = CreateToneClip("HeadshotPing", 0.085f, 2050f, 2600f, 0.54f);
            _reloadClip = CreateToneClip("ReloadClick", 0.14f, 480f, 920f, 0.38f);
            _ammoClip = CreateToneClip("AmmoPickup", 0.17f, 680f, 1260f, 0.46f);
            _hurtClip = CreateGunshotClip("HurtThump", 0.14f, 130f, 48f, 0.55f, 0.30f);
            _victoryClip = CreateToneClip("VictoryChime", 0.42f, 523f, 1046f, 0.48f);
            _clickClip = CreateToneClip("UiClick", 0.032f, 940f, 760f, 0.28f);
            _droneChargeClip = CreateToneClip("DroneCharge", 0.28f, 460f, 1380f, 0.26f);
            _droneShotClip = CreateToneClip("DroneZap", 0.10f, 1180f, 320f, 0.34f);
            _droneExplodeClip = CreateGunshotClip("DroneExplode", 0.28f, 210f, 38f, 0.65f, 0.68f);
        }

        public void PlayWeaponFire(bool isPistol)
        {
            if (_source == null) return;
            _source.pitch = Random.Range(0.95f, 1.05f);
            _source.PlayOneShot(isPistol ? _pistolClip : _smgClip, isPistol ? 0.58f : 0.38f);
        }

        public void PlayHitmarker(bool headshot) => PlayOneShot(headshot ? _headshotClip : _hitClip, 0.54f);
        public void PlayReload() => PlayOneShot(_reloadClip, 0.46f);
        public void PlayAmmoPickup() => PlayOneShot(_ammoClip, 0.52f);
        public void PlayHurt() => PlayOneShot(_hurtClip, 0.54f);
        public void PlayVictory() => PlayOneShot(_victoryClip, 0.58f);
        public void PlayClick() => PlayOneShot(_clickClip, 0.35f);
        public void PlayDroneCharge() => PlayOneShot(_droneChargeClip, 0.40f);
        public void PlayDroneShot() => PlayOneShot(_droneShotClip, 0.42f);
        public void PlayDroneExplode() => PlayOneShot(_droneExplodeClip, 0.56f);

        private void PlayOneShot(AudioClip clip, float volume)
        {
            if (_source != null && clip != null)
            {
                _source.pitch = 1f;
                _source.PlayOneShot(clip, volume);
            }
        }

        private static AudioClip CreateGunshotClip(string name, float duration, float startFreq, float endFreq, float gain, float snapMix)
        {
            const int sampleRate = 22050;
            int count = Mathf.Max(64, Mathf.RoundToInt(sampleRate * duration));
            float[] data = new float[count];
            var rng = new System.Random(name.GetHashCode());
            float phase = 0f;

            for (int i = 0; i < count; i++)
            {
                float u = i / (float)count;
                float transient = i < 160 ? 1.0f : Mathf.Exp(-14f * u);
                float decay = Mathf.Pow(1f - u, 2.2f);
                float freq = Mathf.Lerp(startFreq, endFreq, Mathf.Sqrt(u));
                phase += (2f * Mathf.PI * freq) / sampleRate;
                float crack = (float)(rng.NextDouble() * 2.0 - 1.0) * snapMix * (0.35f + 0.65f * transient);
                float punch = Mathf.Sin(phase) * (1f - snapMix * 0.45f) * decay;
                data[i] = Mathf.Clamp((punch + crack * decay) * gain, -0.95f, 0.95f);
            }

            var clip = AudioClip.Create(name, count, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateToneClip(string name, float duration, float startFreq, float endFreq, float amp)
        {
            const int sampleRate = 22050;
            int count = Mathf.Max(64, Mathf.RoundToInt(sampleRate * duration));
            float[] data = new float[count];
            float phase = 0f;

            for (int i = 0; i < count; i++)
            {
                float u = i / (float)count;
                float freq = Mathf.Lerp(startFreq, endFreq, u);
                phase += (2f * Mathf.PI * freq) / sampleRate;
                float env = Mathf.Sin(Mathf.PI * u);
                data[i] = Mathf.Sin(phase) * env * amp;
            }

            var clip = AudioClip.Create(name, count, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}

using UnityEngine;

namespace Blackheads.Face
{
    // Per-view render state. K7 owns dimensions and K4 owns travel and delays.
    // These values never feed back into the session or the preferences file.
    public sealed class SkinAppearance
    {
        static readonly int OilId = Shader.PropertyToID("_SkinOil");
        static readonly int ToneId = Shader.PropertyToID("_SkinTone");
        readonly Material skin, hair;

        internal SkinAppearance(Material skin, Material hair)
        {
            this.skin = skin;
            this.hair = hair;
        }

        public float Size { get; private set; }
        public float Depth { get; private set; }
        public float Hardness { get; private set; }
        public float Elasticity { get; private set; }
        public float Oil { get; private set; }
        public float Tone { get; private set; }
        public bool LowDetail { get; internal set; }

        // Higher elasticity returns to rest faster. The neutral profile keeps F8's timing.
        internal float RecoveryTime { get; private set; }
        internal float Compliance { get; private set; }

        public void Apply(float size, float depth, float hardness, float elasticity, float oil, float tone)
        {
            // Keep the confirmed controls available for inspection. Scaling here would
            // apply Size twice, or change the exit relative to the confirmed Path.
            Size = size;
            Depth = depth;
            Hardness = hardness;
            Elasticity = elasticity;
            RecoveryTime = Mathf.Pow(2, 1 - 2*elasticity);
            Compliance = 1 + .3f*(.5f - elasticity);
            Oil = oil;
            Tone = tone;
            skin.SetFloat(OilId, oil);
            skin.SetFloat(ToneId, tone);
            hair.SetFloat(OilId, oil);
            hair.SetFloat(ToneId, tone);
        }
    }
}

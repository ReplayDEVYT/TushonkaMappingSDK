// Field-only authoring schema for the serialized audio clips in 48982.
#pragma warning disable 0649, 0169, 0414

namespace EFT
{
    [global::System.Serializable]
    public class AudioMultipleClipContainer
    {
        [global::UnityEngine.SerializeField]
        public global::UnityEngine.AudioClip[] _clips = new global::UnityEngine.AudioClip[0];
        [global::UnityEngine.SerializeField]
        public float _volume = 1f;
        [global::UnityEngine.SerializeField]
        public int _maxDistance = 100;
    }
}

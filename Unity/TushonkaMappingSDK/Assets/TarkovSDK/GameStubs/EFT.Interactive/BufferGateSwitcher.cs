// Field-only authoring schema for 48982.
#pragma warning disable 0649, 0169, 0414

namespace EFT.Interactive
{
    public class BufferGateSwitcher : global::EFT.Interactive.Switch
    {
        [global::UnityEngine.SerializeField]
        public bool _isOpeningEntranceGates;
        [global::UnityEngine.SerializeField]
        public global::UnityEngine.AudioClip _successfulInteractionSound;
        [global::UnityEngine.SerializeField]
        public global::UnityEngine.AudioClip _rejectedInteractionSound;
    }
}

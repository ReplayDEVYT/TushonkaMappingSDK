// Field-only authoring schema for 48982.
#pragma warning disable 0649, 0169, 0414

namespace EFT.Interactive
{
    public class BufferGates : global::EFT.Interactive.Switch
    {
        [global::UnityEngine.SerializeField]
        public global::UnityEngine.AnimationCurve _gatesMovementCurve;
        [global::UnityEngine.SerializeField]
        public global::UnityEngine.AnimationCurve _gatesCloseMovementCurve;
        [global::UnityEngine.SerializeField]
        public global::GameObjectsToggleByDistance gatePartsDisabler;
        [global::UnityEngine.SerializeField]
        public global::UnityEngine.AudioClip _gatesOpenSound;
        [global::UnityEngine.SerializeField]
        public global::UnityEngine.AudioClip _gatesCloseSound;
        [global::UnityEngine.SerializeField]
        public float _curveValueOnStartAutoClosing = 0.86f;
    }
}

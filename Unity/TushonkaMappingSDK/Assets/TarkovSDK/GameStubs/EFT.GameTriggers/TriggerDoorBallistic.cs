// Field-only authoring schema for 48982.
#pragma warning disable 0649, 0169, 0414

namespace EFT.GameTriggers
{
    public class TriggerDoorBallistic : global::EFT.GameTriggers.TriggerBallistic
    {
        [global::UnityEngine.SerializeField]
        public global::EFT.Interactive.Door _door;
        [global::UnityEngine.SerializeField]
        public global::EFT.GameTriggers.TriggerDoorBallistic.ETriggerCheck _triggerChecks = global::EFT.GameTriggers.TriggerDoorBallistic.ETriggerCheck.IsBreachAngle;

        [global::System.Flags]
        public enum ETriggerCheck
        {
            None = 1,
            IsBreachAngle = 2
        }
    }
}

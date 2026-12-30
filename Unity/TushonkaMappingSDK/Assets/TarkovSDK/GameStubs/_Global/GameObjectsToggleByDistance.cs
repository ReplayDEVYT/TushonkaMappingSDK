// Field-only authoring schema for the moving parts of 48982 buffer gates.
#pragma warning disable 0649, 0169, 0414

public class GameObjectsToggleByDistance : global::UnityEngine.MonoBehaviour
{
    [global::UnityEngine.SerializeField]
    public bool defaultObjectsState = true;
    [global::UnityEngine.SerializeField]
    public global::System.Collections.Generic.List<global::UnityEngine.GameObject> objectsForToggle = new global::System.Collections.Generic.List<global::UnityEngine.GameObject>();
    [global::UnityEngine.SerializeField]
    public global::UnityEngine.Transform pointForCalculation;
    [global::UnityEngine.SerializeField]
    public float distanceForToggle = 0.6f;
    [global::UnityEngine.SerializeField]
    public bool autoStart;
}

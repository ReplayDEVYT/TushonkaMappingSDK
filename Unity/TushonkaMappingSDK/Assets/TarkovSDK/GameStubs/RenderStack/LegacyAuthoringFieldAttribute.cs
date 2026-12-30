#if UNITY_EDITOR
namespace TarkovSDK
{
    // Keep a field in old authoring scenes without consuming bytes when reading a 5.0.1 donor.
    [global::System.AttributeUsage(global::System.AttributeTargets.Field)]
    public sealed class LegacyAuthoringFieldAttribute : global::System.Attribute
    {
    }
}
#endif

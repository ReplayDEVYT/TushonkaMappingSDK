using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TarkovSDK.Editor
{
    // SDK exports and the preview tools rely on the same first match and
    // iteration order as the legacy searches. Unity 6.5 returns unsorted arrays.
    internal static class TarkovSceneObjects
    {
        static T[] Ordered<T>(T[] items) where T : Object
        {
            if (items.Length > 1)
                Array.Sort(items, (a, b) => a.GetEntityId().CompareTo(b.GetEntityId()));
            return items;
        }

        public static T[] All<T>(FindObjectsInactive inactive = FindObjectsInactive.Exclude) where T : Object
            => Ordered(Object.FindObjectsByType<T>(inactive));

        public static Object[] All(Type type, FindObjectsInactive inactive)
            => Ordered(Object.FindObjectsByType(type, inactive));

        public static T First<T>(FindObjectsInactive inactive = FindObjectsInactive.Exclude) where T : Object
        {
            var items = Object.FindObjectsByType<T>(inactive);
            if (items.Length == 0) return null;
            var first = items[0];
            for (int i = 1; i < items.Length; i++)
                if (items[i].GetEntityId() < first.GetEntityId())
                    first = items[i];
            return first;
        }
    }
}

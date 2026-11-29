using System;
using UnityEngine;

/// <summary>Физические запросы с повторным использованием буфера. При заполнении PhysX может вернуть любое подмножество попаданий.</summary>
internal static class PhysicsHits
{
    internal static int Raycast(PhysicsScene scene, Vector3 origin, Vector3 direction, float distance, int mask, ref RaycastHit[] hits)
    {
        while (true)
        {
            int count = scene.Raycast(origin, direction, hits, distance, mask, QueryTriggerInteraction.Ignore);
            if (count < hits.Length) return count;
            Array.Resize(ref hits, checked(hits.Length * 2));
        }
    }

    internal static int OverlapSphere(PhysicsScene scene, Vector3 center, float radius, int mask, ref Collider[] hits)
    {
        while (true)
        {
            int count = scene.OverlapSphere(center, radius, hits, mask, QueryTriggerInteraction.Ignore);
            if (count < hits.Length) return count;
            Array.Resize(ref hits, checked(hits.Length * 2));
        }
    }
}

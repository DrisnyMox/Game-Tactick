using System;
using UnityEngine;

/// <summary>
/// Своя вода карты: какой материал воды VoxelArena ставит этому биому. Шейдер у всех один (VoxelWater),
/// материалы отличаются числами: мутность, рябь, пена, блики на дне.
/// </summary>
[Serializable]
public struct BiomeWater
{
    public ArenaBiome biome;
    public Material material;
}

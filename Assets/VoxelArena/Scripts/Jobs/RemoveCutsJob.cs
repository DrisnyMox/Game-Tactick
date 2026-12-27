using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;

/// <summary>Убирает куски одного обломка из общего списка FragmentCuts: он сдвинулся, раскололся или исчез</summary>
[BurstCompile]
struct RemoveCutsJob : IJob
{
    public int fragment;
    public NativeList<SeamCut> cuts;

    public void Execute()
    {
        for (int i = cuts.Length - 1; i >= 0; i--)
            if (cuts[i].fragment == fragment)
                cuts.RemoveAtSwapBack(i);
    }
}

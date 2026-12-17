using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/// <summary>
/// Детерминированная раскладка острова базы (ArenaShape.Base): песчаный двор с ровными площадками под станции,
/// пологий пляж в бирюзовую лагуну, приподнятая травянистая терраса с руинами старого мира и дальние островки.
/// </summary>
public static class BaseLayout
{
    public const int SeaLevel = 8;
    const int WaterDrop = 1;
    const float VoxelMeters = 0.2260206f;

    public static ArenaLayoutGenerator.Pending Schedule(ArenaGenSettings settings, int sizeX, int sizeY, int sizeZ, int cellVoxels)
    {
        var layout = new ArenaLayout(sizeX, sizeZ)
        {
            seaLevel = SeaLevel,
            waterDropVoxels = WaterDrop,
            wadeableWater = true,
            grassRaiseVoxels = 1,
            fineSurface = true,
            isBase = true,
        };

        var info = new NativeArray<int>(ArenaLayoutGenerator.InfoCount, Allocator.Persistent);
        var axis = new NativeArray<float2>(1, Allocator.Persistent);
        var noiseMaps = new NativeArray<float4>(1, Allocator.Persistent);

        var handle = new BaseJob
        {
            sx = sizeX,
            sz = sizeZ,
            k = cellVoxels,
            seaTop = SeaLevel * cellVoxels - WaterDrop,
            seed = (uint)math.max(1, settings.seed),
            outSurface = layout.surface,
            outHeight = layout.height,
            outWaterTop = layout.waterTop,
            outFlags = layout.flags,
            outTrees = layout.trees,
            outRocks = layout.rocks,
            outGates = layout.gates,
            outInfo = info,
            outAxis = axis,
        }.Schedule();
        JobHandle.ScheduleBatchedJobs();

        return new ArenaLayoutGenerator.Pending
        {
            layout = layout,
            noiseMaps = noiseMaps,
            info = info,
            axis = axis,
            handle = handle,
        };
    }

    [BurstCompile(FloatMode = FloatMode.Strict)]
    struct BaseJob : IJob
    {
        public int sx, sz, k, seaTop;
        public uint seed;

        public NativeArray<float> outSurface;
        public NativeArray<int> outHeight;
        public NativeArray<int> outWaterTop;
        public NativeArray<byte> outFlags;
        public NativeList<int2> outTrees;
        public NativeList<int2> outRocks;
        public NativeList<int2> outGates;
        public NativeArray<int> outInfo;
        public NativeArray<float2> outAxis;

        float CellMeters => k * VoxelMeters;

        int2 WorldToCell(float wx, float wz)
        {
            int cx = math.clamp((int)math.round(wx / CellMeters + sx * 0.5f - 0.5f), 2, sx - 3);
            int cz = math.clamp((int)math.round(wz / CellMeters + sz * 0.5f - 0.5f), 2, sz - 3);
            return new int2(cx, cz);
        }

        public void Execute()
        {
            float cellM = CellMeters;
            float baseSand = seaTop + 1f; // 16: верхний торец песка двора ровно на world y = 0

            for (int z = 0; z < sz; z++)
            {
                float wz = (z - sz * 0.5f + 0.5f) * cellM;
                for (int x = 0; x < sx; x++)
                {
                    float wx = (x - sx * 0.5f + 0.5f) * cellM;
                    int i = z * sx + x;

                    // Органичный компактный остров-бухта: уютный двор у выхода на причал (+Z) и зеленый тропический гребень позади
                    float n1 = noise.snoise(new float2(wx * 0.07f + 3.1f, wz * 0.07f - 1.7f));
                    float n2 = noise.snoise(new float2(wx * 0.15f - 5.4f, wz * 0.15f + 2.3f));
                    float islandR = math.length(new float2(wx / 14.5f, (wz + 3.4f) / 11.8f)) - 0.10f * n1 - 0.04f * n2;

                    // Песчаный мыс выхода на причал (берег аккуратно подходит к z ~ +5.8 м)
                    float pierTongue = math.length(new float2(wx / 3.2f, (wz - 4.8f) / 2.6f)) - 0.05f * n2;
                    float shoreDist = math.min(islandR, pierTongue);

                    // Уютный ровный песчаный двор (y = 0) между Верстаком (-5.2), Складом (-6.8), Торговцем (+6.0) и Пирсом (+5.5)
                    float courtBoxX = math.max(0f, math.abs(wx) - 6.8f);
                    float courtBoxZ = math.max(0f, math.abs(wz + 2.0f) - 5.2f);
                    float courtDist = math.length(new float2(courtBoxX, courtBoxZ)) - 1.8f;
                    float pierPathDist = math.max(math.abs(wx) - 2.3f, math.max(-1.0f - wz, wz - 6.0f));
                    bool inCourtyard = courtDist <= 0f || pierPathDist <= 0f;

                    // Ровные площадки под бетонные руины вплотную за станциями
                    bool inLeftRuinPad = wx >= -12.4f && wx <= -7.6f && wz >= -5.6f && wz <= 3.8f;
                    bool inBackRuinPad = wx >= -8.6f && wx <= 7.8f && wz >= -13.4f && wz <= -8.4f;
                    bool inRightRuinPad = wx >= 7.0f && wx <= 12.0f && wz >= -4.2f && wz <= 4.0f;
                    bool inFlatPad = inCourtyard || inLeftRuinPad || inBackRuinPad || inRightRuinPad;

                    // Островок колоннады в левой бухте, дальние островки и зелёный тыловой мыс
                    float isletLeft = math.length(new float2((wx + 14.8f) / 3.8f, (wz - 20.0f) / 3.8f)) - 0.08f * n1;
                    float isletRight = math.length(new float2((wx - 17.5f) / 3.4f, (wz - 21.5f) / 3.4f)) - 0.08f * n2;
                    float backHeadland = math.length(new float2((wx + 16.5f) / 7.8f, (wz + 14.5f) / 6.5f)) - 0.09f * n1;

                    float h;
                    byte flag = ArenaLayout.FlagSand;

                    if (inFlatPad)
                    {
                        h = baseSand;
                    }
                    else if (shoreDist < 1.0f)
                    {
                        // Суша главного острова: плавный берег от воды (15.5) к двору (16) и террасе позади (16..20.5)
                        float inland = 1.0f - shoreDist;
                        h = math.clamp(15.25f + inland * 2.1f, 15.2f, 16.5f);

                        // Задняя возвышенность за пределами двора — зелёная тропическая терраса (без каменной «лестницы» у торговца)
                        bool backOrFlank = wz < -9.4f || (wx < -10.8f && wz < 2.5f);
                        if (backOrFlank && inland > 0.12f)
                        {
                            float hill = math.saturate((inland - 0.12f) / 0.45f) * (2.6f + 1.1f * n1);
                            h = math.max(h, baseSand + hill);
                            if (hill > 0.40f)
                                flag = 0; // Трава на возвышенности
                        }

                        // Отдельные прибрежные валуны на дальних краях мыса
                        if ((wx < -12.8f && wz < 2.0f || wx > 12.2f && wz < 2.0f) && inland > 0.10f && n2 > 0.25f)
                        {
                            flag = ArenaLayout.FlagRock;
                            h += 1.0f;
                        }
                    }
                    else if (backHeadland < 1.0f)
                    {
                        float inland = 1.0f - backHeadland;
                        h = 15.3f + inland * 4.8f;
                        flag = inland > 0.25f ? (byte)0 : ArenaLayout.FlagSand;
                    }
                    else if (isletLeft < 1.0f)
                    {
                        float inland = 1.0f - isletLeft;
                        h = 15.2f + inland * 2.4f;
                        flag = inland > 0.35f ? (byte)0 : ArenaLayout.FlagSand;
                    }
                    else if (isletRight < 1.0f)
                    {
                        float inland = 1.0f - isletRight;
                        h = 15.1f + inland * 2.1f;
                        flag = inland > 0.45f ? ArenaLayout.FlagRock : ArenaLayout.FlagSand;
                    }
                    else
                    {
                        // Дно лагуны: сначала широкая бирюзовая отмель 1–3 вокселя, к краям карты уходит глубже
                        float seaDist = math.min(shoreDist - 1.0f, math.min(isletLeft - 1.0f, math.min(isletRight - 1.0f, backHeadland - 1.0f)));
                        float edgeDist = math.min(math.min(wx + 35.5f, 35.5f - wx), math.min(wz + 35.5f, 35.5f - wz));
                        float shallow = 14.8f - seaDist * 2.6f + 0.35f * n1;
                        float outerDrop = math.saturate(1.0f - edgeDist / 10.0f) * 3.8f;
                        h = math.clamp(shallow - outerDrop, 8.5f, 14.8f);
                    }

                    // Под пирсом и лодкой гарантируем плавную округлую бирюзовую лагуну без прямоугольных вырезов
                    float boatBasin = math.length(new float2((wx - 0.9f) / 4.8f, (wz - 11.8f) / 5.4f));
                    if (boatBasin < 1.0f && shoreDist > 0.96f && h > 13.3f)
                        h = math.min(h, 13.0f);

                    // Если рядом со двором, не опускаем границу резче чем шаг в один воксель
                    outSurface[i] = h;
                    // outHeight хранится в грубых клетках (по k вокселей), как в IslandLayout: иначе Rock (через writer масштаба k) улетит в 2x по высоте
                    outHeight[i] = (int)math.floor(h / k);
                    outWaterTop[i] = seaTop;
                    outFlags[i] = flag;
                }
            }

            // Точка базы: центр двора (gates нужны генератору для BaseOne/GateOne и лога)
            var center = WorldToCell(0f, 0f);
            outGates.Add(center);
            outGates.Add(center);
            outInfo[ArenaLayoutGenerator.InfoBaseAx] = center.x;
            outInfo[ArenaLayoutGenerator.InfoBaseAz] = center.y;
            outInfo[ArenaLayoutGenerator.InfoBaseBx] = center.x;
            outInfo[ArenaLayoutGenerator.InfoBaseBz] = center.y;
            outInfo[ArenaLayoutGenerator.InfoRegions] = 1;
            outInfo[ArenaLayoutGenerator.InfoConnected] = 1;
            outInfo[ArenaLayoutGenerator.InfoCaptures] = 1;
            outAxis[0] = new float2(0f, 1f);

            // Кураторские пальмы, деревья джунглей и кусты: плотный тропический контур, как на концептах
            AddTree(WorldToCell(-8.6f, -8.8f), true);
            AddTree(WorldToCell(-12.0f, -2.5f), false);
            AddTree(WorldToCell(-10.8f, 3.6f), true);
            AddTree(WorldToCell(-3.8f, -13.0f), true);
            AddTree(WorldToCell(3.8f, -12.4f), true);
            AddTree(WorldToCell(-11.6f, -12.2f), false);
            AddTree(WorldToCell(0.5f, -14.8f), false);
            AddTree(WorldToCell(8.6f, -11.5f), false);
            AddTree(WorldToCell(10.6f, -4.4f), true);
            AddTree(WorldToCell(10.2f, 3.6f), true);
            AddTree(WorldToCell(12.2f, -9.8f), false);
            AddTree(WorldToCell(-15.5f, 20.4f), true);
            AddTree(WorldToCell(17.8f, 21.8f), true);

            // Прибрежные валуны по краям пляжа и на мелководье
            outRocks.Add(WorldToCell(-9.0f, 5.6f));
            outRocks.Add(WorldToCell(7.8f, 5.2f));
            outRocks.Add(WorldToCell(-11.2f, 4.2f));
            outRocks.Add(WorldToCell(10.0f, 2.2f));
            outRocks.Add(WorldToCell(-11.8f, 14.2f));
            outRocks.Add(WorldToCell(11.4f, 14.0f));
            outRocks.Add(WorldToCell(16.6f, 20.4f));
        }

        void AddTree(int2 cell, bool forcePalm)
        {
            int idx = cell.y * sx + cell.x;
            if (forcePalm)
                outFlags[idx] |= ArenaLayout.FlagSand;
            else
                outFlags[idx] = (byte)(outFlags[idx] & ~ArenaLayout.FlagSand);
            outTrees.Add(cell);
        }
    }
}

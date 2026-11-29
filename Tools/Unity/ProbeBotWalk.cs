using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

// Доходит ли рейдер сам из одного края карты до другого. Один рейдер ставится на крайнюю точку суши или мелководья
// (вода не глубже, чем пускает игрока), цель - противоположный край: как услышанный шум (heardPosition), туда
// рейдер идёт по NavMesh своим ходом (ShooterBot.Roam -> FollowPath), бегом. Все персонажи в одной команде,
// чтобы рейдер не отвлекался на бой. Два прохода: запад-восток, потом юг-север.
// Каждую секунду пишется место; где рейдер за 5 с сдвинулся меньше чем на 1 м - застревание (место, путь оттуда).
// Запуск в Play сцены Raid (после сборки NavMesh), дважды:
//  1-й запуск ставит рейдера и запускает проходы, пишет ход в Temp/ProbeBotWalk.txt;
//  2-й и дальше - показывает этот файл; когда в конце «Готово», проходы закончились.
// unity command run_script --file Tools/Unity/ProbeBotWalk.cs --project-path "<путь к проекту>"
// Перед запуском - копия ключа Profile.v1 из PlayerPrefs (вылазка в Play забирает рюкзак профиля).
public static class ProbeBotWalk
{
    const string Running = "ProbeBotWalk.running";
    const string LogFile = "Temp/ProbeBotWalk.txt";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    // Глубже этого рейдер мог бы идти по дну, а игрок нет (RaidDirector.maxWadeVoxels 4): края берутся мельче
    const int MaxDepth = 3;
    const int Step = 16;

    class Leg
    {
        public string name;
        public Vector3 from, to;
        public float pathLength;
    }

    public static string Main()
    {
        Application.runInBackground = true;
        // Запуск, оборванный без записи «Готово» (Play остановлен извне), не держит пробу: файл давно не пишется
        if (SessionState.GetBool(Running, false) && File.Exists(LogFile) &&
            (System.DateTime.Now - File.GetLastWriteTime(LogFile)).TotalSeconds > 30)
            SessionState.SetBool(Running, false);
        if (SessionState.GetBool(Running, false))
        {
            var text = File.Exists(LogFile) ? File.ReadAllText(LogFile) : "файла хода нет";
            if (text.Contains("Готово"))
                SessionState.SetBool(Running, false);
            return text;
        }

        var arena = Object.FindAnyObjectByType<VoxelArena>();
        var nav = Object.FindAnyObjectByType<ArenaNavMesh>();
        if (!nav.HasNavMesh)
            return "NavMesh ещё не собран";
        var filter = new NavMeshQueryFilter { agentTypeID = nav.AgentTypeID, areaMask = NavMesh.AllAreas };

        // Точки сетки на NavMesh, где вода не глубже MaxDepth
        var points = new List<Vector3>();
        for (int z = Step / 2; z < arena.Dims.z; z += Step)
            for (int x = Step / 2; x < arena.Dims.x; x += Step)
            {
                if (WaterDepth(arena, x, z) > MaxDepth)
                    continue;
                var ground = arena.VoxelToWorld(new Unity.Mathematics.float3(x + 0.5f, arena.GroundY(x, z) + 1, z + 0.5f));
                if (NavMesh.SamplePosition(ground, out var hit, 1f, filter))
                    points.Add(hit.position);
            }

        var legs = new List<Leg>();
        var path = new NavMeshPath();
        AddLeg("запад-восток", p => p.x);
        AddLeg("юг-север", p => p.z);
        if (legs.Count == 0)
            return "нет пар крайних точек с полным путём";

        // Рейдер, который пойдёт; все в команде игрока, чтобы никто ни на кого не нападал
        ShooterBot walker = null;
        foreach (var bot in Object.FindObjectsByType<ShooterBot>())
            if (bot.Raider && !bot.GetComponent<CharacterHealth>().IsDead && walker == null)
                walker = bot;
        int team = -1;
        foreach (var character in CharacterHealth.All)
            if (!character.GetComponent<SurvivorShooter>().BotControlled)
                team = character.Team;
        foreach (var character in CharacterHealth.All)
            character.SetTeam(team);

        var log = new StringBuilder();
        log.AppendLine($"сид {arena.Seed}, рейдер {walker.name}");
        File.WriteAllText(LogFile, log.ToString());
        SessionState.SetBool(Running, true);

        var controller = walker.GetComponent<CharacterController>();
        var self = walker.GetComponent<CharacterHealth>();
        int leg = -1;
        float legStart = 0f, timeout = 0f, nextSample = 0f, stuckSince = -1f;
        var samples = new List<(float time, Vector3 position)>();
        var stuck = new List<(Vector3 position, float since, float until)>();

        StartLeg(0);
        EditorApplication.update += Tick;
        // Перекомпиляция в Play перезагружает домен: обработчик пропадает, воксели и списки персонажей сброшены
        AssemblyReloadEvents.beforeAssemblyReload += Interrupted;
        return log + $"запущено проходов {legs.Count}, ход - в {LogFile}, запустить пробу ещё раз";

        void AddLeg(string name, System.Func<Vector3, float> axis)
        {
            var sorted = new List<Vector3>(points);
            sorted.Sort((a, b) => axis(a).CompareTo(axis(b)));
            // Из нескольких крайних с каждой стороны - первая пара с полным путём
            for (int i = 0; i < 10 && i < sorted.Count; i++)
                for (int j = sorted.Count - 1; j >= sorted.Count - 10 && j > i; j--)
                {
                    NavMesh.CalculatePath(sorted[i], sorted[j], filter, path);
                    if (path.status != NavMeshPathStatus.PathComplete)
                        continue;
                    legs.Add(new Leg { name = name, from = sorted[i], to = sorted[j], pathLength = Length(path) });
                    return;
                }
        }

        void StartLeg(int index)
        {
            leg = index;
            var l = legs[leg];
            controller.enabled = false;
            walker.transform.position = l.from + Vector3.up * 0.1f;
            controller.enabled = true;
            walker.BeginRaid();
            typeof(ShooterBot).GetField("heardPosition", Private).SetValue(walker, l.to);
            typeof(ShooterBot).GetField("heardUntil", Private).SetValue(walker, float.MaxValue);
            legStart = Time.time;
            // Бегом ~5 м/с; втрое дольше пути и полминуты сверху - на прыжки и обходы
            timeout = l.pathLength / 5f * 3f + 30f;
            samples.Clear();
            stuck.Clear();
            stuckSince = -1f;
            nextSample = Time.time;
            Append($"{l.name}: от {l.from} до {l.to}, по прямой {Flat(l.to - l.from).magnitude:0} м, " +
                   $"путь NavMesh {l.pathLength:0} м, предел {timeout:0} с");
        }

        void Interrupted()
        {
            EditorApplication.update -= Tick;
            Append("Прервано: перезагрузка домена (перекомпиляция скриптов). Готово");
        }

        void Finish(string line)
        {
            EditorApplication.update -= Tick;
            AssemblyReloadEvents.beforeAssemblyReload -= Interrupted;
            Append(line);
        }

        void Tick()
        {
            if (!EditorApplication.isPlaying || walker == null)
            {
                Finish("Play закончился до конца проходов. Готово");
                return;
            }
            if (Time.time < nextSample)
                return;
            nextSample = Time.time + 1f;

            var l = legs[leg];
            var position = walker.transform.position;
            float elapsed = Time.time - legStart;
            samples.Add((elapsed, position));

            // Застревание: за последние 5 с сдвинулся меньше чем на 1 м
            int back = samples.Count - 6;
            bool standing = back >= 0 && Flat(position - samples[back].position).magnitude < 1f;
            if (standing && stuckSince < 0f)
                stuckSince = samples[back].time;
            if (!standing && stuckSince >= 0f)
            {
                stuck.Add((samples[samples.Count - 2].position, stuckSince, elapsed));
                stuckSince = -1f;
            }

            float left = Flat(l.to - position).magnitude;
            bool reached = left <= 4.5f;
            if (samples.Count % 10 == 0)
                Append($"  {elapsed:0} с: {position}, до цели по прямой {left:0} м");
            if (!reached && elapsed < timeout && !self.IsDead)
                return;

            if (stuckSince >= 0f)
                stuck.Add((position, stuckSince, elapsed));
            float walked = 0f;
            for (int i = 1; i < samples.Count; i++)
                walked += Flat(samples[i].position - samples[i - 1].position).magnitude;
            Append(reached
                ? $"  ДОШЁЛ за {elapsed:0} с, прошёл {walked:0} м"
                : $"  НЕ ДОШЁЛ за {elapsed:0} с{(self.IsDead ? " (уничтожен)" : "")}: стоит в {position}, " +
                  $"до цели {left:0} м, прошёл {walked:0} м");
            foreach (var (p, since, until) in stuck)
            {
                NavMesh.SamplePosition(p, out var from, 2f, filter);
                NavMesh.CalculatePath(from.position, l.to, filter, path);
                Append($"  стоял с {since:0} по {until:0} с в {p}, путь оттуда {path.status}, " +
                       $"вода {WaterDepth(arena, Mathf.FloorToInt(arena.WorldToVoxel(p).x), Mathf.FloorToInt(arena.WorldToVoxel(p).z))} вокс.");
            }

            if (leg + 1 < legs.Count)
            {
                StartLeg(leg + 1);
                return;
            }
            Finish("Готово");
        }
    }

    static void Append(string line) => File.AppendAllText(LogFile, line + "\n");

    static float Length(NavMeshPath path)
    {
        var corners = path.corners;
        float length = 0f;
        for (int i = 1; i < corners.Length; i++)
            length += Vector3.Distance(corners[i - 1], corners[i]);
        return length;
    }

    static int WaterDepth(VoxelArena arena, int x, int z)
    {
        int y = arena.SurfaceY(x, z), depth = 0;
        while (y + depth < arena.Dims.y && arena.GetBlock(new Unity.Mathematics.int3(x, y + depth, z)) == VoxelBlocks.Water)
            depth++;
        return depth;
    }

    static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
}

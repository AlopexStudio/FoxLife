using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;

namespace FoxLife
{
    // Общие выделения процесса проверяются отдельно от счётчика главного потока.
    internal static class BenchAllocations
    {
        internal static Func<bool, long> TotalCounter()
        {
            try
            {
                var method = typeof(GC).GetMethod("GetTotalAllocatedBytes", new[] { typeof(bool) });
                if (method == null) return null;
                var read = (Func<bool, long>)Delegate.CreateDelegate(typeof(Func<bool, long>), method);
                long before = read(false);
                var test = new byte[1024 * 1024];
                long after = read(false);
                GC.KeepAlive(test);
                return after - before >= 1024 * 1024 ? read : null;
            }
            catch (Exception) { return null; }
        }
    }

    internal static class BenchConfiguration
    {
        internal const int Width = 1600, Height = 900;
        internal static void Apply()
        {
            Screen.SetResolution(Width, Height, FullScreenMode.Windowed);
            GfxSettings.Load();
            GfxSettings.Detail = 100; GfxSettings.Mid = 380; GfxSettings.View = 1;
            GfxSettings.Trees = 1; GfxSettings.Shadows = 2; GfxSettings.Msaa = 4;
            GfxSettings.Scale = 1; GfxSettings.Fauna = true;
            GfxSettings.Apply(); // Настройки игрока на диск не записываем.
            QualitySettings.vSyncCount = 0;
            bool unlimited = Array.IndexOf(Environment.GetCommandLineArgs(), "-foxbench-unlimited") >= 0;
            Application.targetFrameRate = unlimited ? -1 : 60;
        }
    }

    [DefaultExecutionOrder(10000)]
    internal sealed class FoxBench : MonoBehaviour
    {
        const int WarmupFrames = 120, StreamFrames = 90, HoldFrames = 120;
        // Unity определяет общий счётчик как сумму счётчиков вызовов отрисовки.
        static readonly string[] DrawParts = { "BRG Draw Calls Count", "BRG Indirect Draw Calls Count",
            "Null Geometry Draw Calls Count", "Null Geometry Indirect Draw Calls Count", "SRP Batcher Draw Calls Count",
            "Standard Draw Calls Count", "Standard Indirect Draw Calls Count", "Standard Instanced Draw Calls Count" };
        sealed class Stop
        {
            internal string name;
            internal Vector2 point;
            internal Stop(string name, Vector2 point) { this.name = name; this.point = point; }
        }
        struct Sample
        {
            internal double frame;
            internal double? main, render, gpu;
            internal long? draws, batches, vertices, triangles, setPass, gcFrame, used, gcUsed, system;
            internal long? mainAlloc, totalAlloc;
        }
        sealed class Phase
        {
            internal string name;
            internal readonly List<Sample> samples = new List<Sample>(HoldFrames);
            internal BenchProbe.Snapshot start, end;
            internal int gc0, gc1, gc2, endGc0, endGc1, endGc2;
        }
        sealed class Counter : IDisposable
        {
            internal readonly string name;
            ProfilerRecorder recorder;
            internal bool valid => recorder.Valid;
            internal Counter(string name, List<ProfilerRecorderHandle> handles)
            {
                this.name = name;
                bool render = name.EndsWith("Draw Calls Count", StringComparison.Ordinal) || name == "Batches Count" || name == "Vertices Count" || name == "Triangles Count" || name == "SetPass Calls Count";
                recorder = new ProfilerRecorder(render ? ProfilerCategory.Render : ProfilerCategory.Memory, name, 1);
                if (!recorder.Valid) foreach (var h in handles)
                {
                    var d = ProfilerRecorderHandle.GetDescription(h);
                    if (d.Name != name) continue;
                    recorder = new ProfilerRecorder(h, 1);
                    break;
                }
                if (recorder.Valid) recorder.Start();
            }
            internal long? Read() => recorder.Valid && recorder.Count > 0 ? (long?)recorder.LastValue : null;
            public void Dispose() { if (recorder.Valid) recorder.Dispose(); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (BenchProbe.Enabled) new GameObject("Замеры FoxLife").AddComponent<FoxBench>();
        }

        readonly FrameTiming[] timings = new FrameTiming[4];
        readonly List<Phase> phases = new List<Phase>();
        readonly Dictionary<string, Counter> counters = new Dictionary<string, Counter>();
        Stop[] route;
        BenchProbe.Snapshot startup, routeEnd;
        Game game;
        int warm, stop, frame;
        bool running, finished;
        ulong lastTimestamp;
        long lastAlloc;
        bool allocAvailable;
        Func<bool, long> totalAllocCounter;
        long lastTotalAlloc;
        readonly List<string> relevantCounters = new List<string>();
        string drawSource;
        float bootAt;
        object overlap;

        void Start()
        {
            bootAt = Time.realtimeSinceStartup;
            try { allocAvailable = BenchProbe.AllocationsAvailable; if (allocAvailable) lastAlloc = GC.GetAllocatedBytesForCurrentThread(); }
            catch (NotSupportedException) { allocAvailable = false; }
            totalAllocCounter = BenchAllocations.TotalCounter();
            if (totalAllocCounter != null) lastTotalAlloc = totalAllocCounter(false);
        }

        void Begin()
        {
            Directory.CreateDirectory(BenchProbe.Output);
            game.ui.screen = GameUI.MenuScreen.None;
            game.autonomy = false; game.SetSpeed(0); game.seasonSetting = 0;
            game.minutes = 3 * 1440 + 12.5f * 60;
            game.weather.locked = true; game.weather.Set(WeatherKind.Clear); game.weather.Snap();
            route = new[]
            {
                new Stop("valley", new Vector2(-45, 5)),
                new Stop("capital", Landmarks.Square),
                new Stop("moss-forest", Island.MossC),
                new Stop("elder-forest", Island.ElderC),
                new Stop("mountains", Island.FrostC),
                new Stop("coast", Island.CapeC),
                new Stop("jump-capital", Landmarks.Square),
                new Stop("jump-coast", Island.SunC),
                new Stop("return-valley", new Vector2(-45, 5))
            };
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            foreach (var handle in handles)
            {
                string name = ProfilerRecorderHandle.GetDescription(handle).Name;
                if (name.IndexOf("Draw", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Batch", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Alloc", StringComparison.OrdinalIgnoreCase) >= 0)
                    if (!relevantCounters.Contains(name)) relevantCounters.Add(name);
            }
            relevantCounters.Sort(StringComparer.Ordinal);
            foreach (string name in new[] { "Draw Calls Count", "Batches Count", "Vertices Count", "Triangles Count", "SetPass Calls Count",
                "GC Allocated In Frame", "Total Used Memory", "GC Used Memory", "System Used Memory" })
                counters[name] = new Counter(name, handles);
            foreach (string name in DrawParts) counters[name] = new Counter(name, handles);
            drawSource = counters["Draw Calls Count"].valid ? "Draw Calls Count" : "sum of Unity draw counters";
            if (drawSource != "Draw Calls Count")
                foreach (string name in DrawParts) if (!counters[name].valid) { drawSource = null; break; }
            Move(route[0].point);
            running = true;
        }

        void Move(Vector2 p)
        {
            var cam = game.cam;
            cam.Follow(null); cam.target = new Vector3(p.x, game.house.terrain.GroundAt(p.x, p.y), p.y);
            cam.yaw = 35; cam.pitch = 35; cam.dist = 55; cam.Snap();
        }

        void Update()
        {
            if (finished) return;
            game = Game.I;
            if (game != null && game.MapError != null) { Fail(game.MapError); return; }
            if (Time.realtimeSinceStartup - bootAt > 1200 && !running) { Fail("Истекло время загрузки мира."); return; }
            if (game == null || game.loading || game.house == null || game.cam == null) return;
            if (!running) { try { Begin(); } catch (Exception e) { Fail(e.ToString()); } return; }
            FrameTiming timing = default;
            bool hasTiming = false;
            if (FrameTimingManager.IsFeatureEnabled())
            {
                FrameTimingManager.CaptureFrameTimings();
                uint n = FrameTimingManager.GetLatestTimings((uint)timings.Length, timings);
                if (n > 0 && timings[0].frameStartTimestamp != 0 && timings[0].frameStartTimestamp != lastTimestamp)
                { timing = timings[0]; lastTimestamp = timing.frameStartTimestamp; hasTiming = true; }
            }
            long? alloc = null;
            if (allocAvailable) { long now = GC.GetAllocatedBytesForCurrentThread(); alloc = now - lastAlloc; lastAlloc = now; }
            long? totalAlloc = null;
            if (totalAllocCounter != null) { long now = totalAllocCounter(false); totalAlloc = now - lastTotalAlloc; lastTotalAlloc = now; }
            if (warm < WarmupFrames)
            {
                if (++warm == WarmupFrames) { startup = BenchProbe.Capture(); StartPhase("valley/stream"); }
                return;
            }
            if (stop >= route.Length) return;
            var s = new Sample
            {
                frame = Time.unscaledDeltaTime * 1000.0,
                main = hasTiming ? Positive(timing.cpuMainThreadFrameTime) : null,
                render = hasTiming ? Positive(timing.cpuRenderThreadFrameTime) : null,
                gpu = hasTiming && FrameTimingManager.GetGpuTimerFrequency() != 0 ? Positive(timing.gpuFrameTime) : null,
                draws = ReadDrawCalls(), batches = Read("Batches Count"), vertices = Read("Vertices Count"), triangles = Read("Triangles Count"),
                setPass = Read("SetPass Calls Count"), gcFrame = Read("GC Allocated In Frame"),
                used = Read("Total Used Memory"), gcUsed = Read("GC Used Memory"), system = Read("System Used Memory"), mainAlloc = alloc, totalAlloc = totalAlloc
            };
            phases[phases.Count - 1].samples.Add(s);
            frame++;
            bool streaming = (phases.Count & 1) == 1;
            if (frame < (streaming ? StreamFrames : HoldFrames)) return;
            EndPhase();
            if (streaming) { StartPhase(route[stop].name + "/hold"); return; }
            stop++;
            if (stop < route.Length) { Move(route[stop].point); StartPhase(route[stop].name + "/stream"); }
            else
            {
                routeEnd = BenchProbe.Capture();
                finished = true;
                StartCoroutine(Finish());
            }
        }

        static double? Positive(double x) => x > 0 && !double.IsInfinity(x) && !double.IsNaN(x) ? (double?)x : null;
        long? Read(string name) => counters[name].Read();
        long? ReadDrawCalls()
        {
            if (drawSource == null) return null;
            if (drawSource == "Draw Calls Count") return Read(drawSource);
            long sum = 0;
            foreach (string name in DrawParts)
            {
                long? value = Read(name);
                if (!value.HasValue) return null;
                sum += value.Value;
            }
            return sum;
        }
        void StartPhase(string name)
        {
            phases.Add(new Phase { name = name, start = BenchProbe.Capture(), gc0 = GC.CollectionCount(0),
                gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2) });
            frame = 0;
        }
        void EndPhase()
        {
            var p = phases[phases.Count - 1]; p.end = BenchProbe.Capture();
            p.endGc0 = GC.CollectionCount(0); p.endGc1 = GC.CollectionCount(1); p.endGc2 = GC.CollectionCount(2);
        }

        static object Stats(List<Sample> samples, Func<Sample, double?> select)
        {
            var values = new List<double>(samples.Count);
            foreach (var sample in samples) { var x = select(sample); if (x.HasValue) values.Add(x.Value); }
            if (values.Count == 0) return null;
            values.Sort();
            double Quantile(double q)
            {
                double at = (values.Count - 1) * q;
                int lo = (int)at, hi = Math.Min(lo + 1, values.Count - 1);
                return values[lo] + (values[hi] - values[lo]) * (at - lo);
            }
            return new Dictionary<string, object> { ["samples"] = values.Count, ["median"] = Quantile(.5),
                ["p95"] = Quantile(.95), ["p99"] = Quantile(.99), ["max"] = values[values.Count - 1] };
        }

        static object Summarize(List<Sample> s) => new Dictionary<string, object>
        {
            ["frameMs"] = Stats(s, x => x.frame), ["mainThreadMs"] = Stats(s, x => x.main),
            ["renderThreadMs"] = Stats(s, x => x.render), ["gpuMs"] = Stats(s, x => x.gpu),
            ["drawCalls"] = Stats(s, x => x.draws), ["batches"] = Stats(s, x => x.batches), ["vertices"] = Stats(s, x => x.vertices),
            ["triangles"] = Stats(s, x => x.triangles), ["setPass"] = Stats(s, x => x.setPass),
            ["gcAllocatedFrameBytes"] = Stats(s, x => x.gcFrame), ["mainThreadAllocatedBytes"] = Stats(s, x => x.mainAlloc),
            ["totalAllocatedBytes"] = Stats(s, x => x.totalAlloc),
            ["totalUsedBytes"] = Stats(s, x => x.used), ["gcUsedBytes"] = Stats(s, x => x.gcUsed), ["systemUsedBytes"] = Stats(s, x => x.system)
        };

        IEnumerator Finish()
        {
            var pairs = new BenchOverlap();
            yield return pairs.Run(game, Move);
            overlap = pairs.Report();
            try
            {
                var reports = new List<object>(); var all = new List<Sample>();
                foreach (var p in phases)
                {
                    all.AddRange(p.samples);
                    reports.Add(new Dictionary<string, object> { ["name"] = p.name, ["metrics"] = Summarize(p.samples),
                        ["gcCollections"] = new[] { p.endGc0 - p.gc0, p.endGc1 - p.gc1, p.endGc2 - p.gc2 },
                        ["work"] = BenchProbe.Report(p.end, p.start) });
                }
                var available = new Dictionary<string, object>();
                foreach (var c in counters) available[c.Key] = c.Value.valid;
                var report = new Dictionary<string, object>
                {
                    ["schema"] = 1, ["completed"] = true, ["revision"] = Argument("-foxbench-revision"),
                    ["buildGuid"] = Application.buildGUID, ["developmentBuild"] = Debug.isDebugBuild,
                    ["version"] = Application.version, ["unity"] = Application.unityVersion,
                    ["generation"] = WorldFile.ActiveGeneration(WorldFile.Dir), ["mapVersion"] = WorldFile.Version,
                    ["os"] = SystemInfo.operatingSystem, ["cpu"] = SystemInfo.processorType, ["cpuCores"] = SystemInfo.processorCount,
                    ["ramMB"] = SystemInfo.systemMemorySize, ["gpu"] = SystemInfo.graphicsDeviceName,
                    ["gpuMemoryMB"] = SystemInfo.graphicsMemorySize, ["graphicsApi"] = SystemInfo.graphicsDeviceType.ToString(),
                    ["graphicsDriver"] = SystemInfo.graphicsDeviceVersion, ["width"] = Screen.width, ["height"] = Screen.height,
                    ["requestedWidth"] = BenchConfiguration.Width, ["requestedHeight"] = BenchConfiguration.Height,
                    ["unlimited"] = Application.targetFrameRate == -1, ["vSync"] = QualitySettings.vSyncCount, ["targetFps"] = Application.targetFrameRate,
                    ["hour"] = game.Hour, ["season"] = game.Season, ["weather"] = game.weather.kind.ToString(),
                    ["graphics"] = new Dictionary<string, object> { ["detail"] = GfxSettings.Detail, ["mid"] = GfxSettings.Mid,
                        ["view"] = GfxSettings.View, ["trees"] = GfxSettings.Trees, ["shadows"] = GfxSettings.Shadows,
                        ["msaa"] = GfxSettings.Msaa, ["scale"] = GfxSettings.Scale, ["fauna"] = GfxSettings.Fauna },
                    ["frameTimingEnabled"] = FrameTimingManager.IsFeatureEnabled(),
                    ["gpuTimerFrequency"] = FrameTimingManager.GetGpuTimerFrequency(),
                    ["mainThreadAllocationCounterAvailable"] = allocAvailable, ["totalAllocationCounterAvailable"] = totalAllocCounter != null,
                    ["profilerCounters"] = available, ["relevantCounterNames"] = relevantCounters, ["drawCallsSource"] = drawSource,
                    ["warmupFrames"] = WarmupFrames, ["streamFrames"] = StreamFrames, ["holdFrames"] = HoldFrames,
                    ["startup"] = BenchProbe.Report(startup), ["routeWork"] = BenchProbe.Report(routeEnd, startup),
                    ["allFrames"] = Summarize(all), ["phases"] = reports, ["overlap"] = overlap
                };
                File.WriteAllText(Path.Combine(BenchProbe.Output, "report.json"), BenchJson.Encode(report), new System.Text.UTF8Encoding(false));
                WriteFrames();
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-foxbench-export") >= 0)
                    WorldFile.ExportBenchReference(Path.Combine(BenchProbe.Output, "meshing-reference.jsonl"));
                Debug.Log("FoxLife: замеры завершены: " + BenchProbe.Output);
                Application.Quit(0);
            }
            catch (Exception e) { Fail(e.ToString()); }
        }

        void WriteFrames()
        {
            using var w = new StreamWriter(Path.Combine(BenchProbe.Output, "frames.csv"), false, new System.Text.UTF8Encoding(false));
            w.WriteLine("phase,frame,frame_ms,main_ms,render_ms,gpu_ms,draws,vertices,triangles,setpass,gc_frame_bytes,main_alloc_bytes,used_bytes,gc_used_bytes,system_bytes,batches,total_alloc_bytes");
            string N(object n) => n == null ? "" : Convert.ToString(n, CultureInfo.InvariantCulture);
            foreach (var p in phases)
                for (int i = 0; i < p.samples.Count; i++)
                {
                    var s = p.samples[i];
                    w.WriteLine(string.Join(",", new[] { p.name, N(i), N(s.frame), N(s.main), N(s.render), N(s.gpu), N(s.draws),
                        N(s.vertices), N(s.triangles), N(s.setPass), N(s.gcFrame), N(s.mainAlloc), N(s.used), N(s.gcUsed), N(s.system), N(s.batches), N(s.totalAlloc) }));
                }
        }

        static string Argument(string key)
        {
            var args = Environment.GetCommandLineArgs(); int i = Array.IndexOf(args, key);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
        void Fail(string message)
        {
            finished = true; Debug.LogError("FoxLife: замеры прерваны. " + message);
            try { Directory.CreateDirectory(BenchProbe.Output); File.WriteAllText(Path.Combine(BenchProbe.Output, "failure.txt"), message); }
            catch (Exception e) { Debug.LogError(e); }
            Application.Quit(2);
        }
        void OnDestroy() { foreach (var c in counters.Values) c.Dispose(); }
    }
}

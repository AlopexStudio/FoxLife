using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace FoxLife
{
    // Синхронные участки измеряются включительно. Пересекающиеся участки нельзя складывать.
    internal enum BenchStage
    {
        MapLoad, MapValidation, MapRead, MapHash, MapInflate, VoxelDecode,
        VoxelMesh, EditableGridMesh, EditableGridRestore, PlantPrototype,
        PlantTile, PlantCombine, TerrainPage, TerrainMesh, TerrainStream, WaterView
    }

    internal enum WorldSource
    {
        Landmarks, DynamicEntities, FarPlants, ValleyProps, ValleyDecor, Plants, ValleyTrees, ValleyFlowers,
        FurnitureCatalog, Furniture, OriginalHouses, GroundColor, Water
    }

    internal enum WorldStep { Generate, Decode, Represent }

    internal static class BenchProbe
    {
        internal static readonly string Output = FindOutput(Environment.GetCommandLineArgs());
        internal static bool Enabled => Output != null;
        static readonly int stages = Enum.GetValues(typeof(BenchStage)).Length;
        static readonly int sources = Enum.GetValues(typeof(WorldSource)).Length;
        static readonly long[] calls = new long[stages], ticks = new long[stages], allocations = new long[stages];
        static readonly long[,] events = new long[sources, 3];
        static readonly bool hasAllocations = AllocationSupported();
        internal static bool AllocationsAvailable => hasAllocations;

        static string FindOutput(string[] args)
        {
            for (int i = 1; i + 1 < args.Length; i++)
                if (args[i] == "-foxbench" && !string.IsNullOrWhiteSpace(args[i + 1]) && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                    return args[i + 1];
            return null;
        }

        static bool AllocationSupported()
        {
            try
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                var test = new byte[4096];
                long after = GC.GetAllocatedBytesForCurrentThread();
                GC.KeepAlive(test);
                return after - before >= 4096;
            }
            catch (NotSupportedException) { return false; }
        }

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            Array.Clear(calls, 0, calls.Length); Array.Clear(ticks, 0, ticks.Length);
            Array.Clear(allocations, 0, allocations.Length); Array.Clear(events, 0, events.Length);
        }

        internal readonly struct Scope : IDisposable
        {
            readonly int stage;
            readonly long start, allocated;
            internal Scope(BenchStage value)
            {
                stage = Enabled ? (int)value : -1;
                start = stage >= 0 ? Stopwatch.GetTimestamp() : 0;
                allocated = stage >= 0 && hasAllocations ? GC.GetAllocatedBytesForCurrentThread() : 0;
            }
            public void Dispose()
            {
                if (stage < 0) return;
                ticks[stage] += Stopwatch.GetTimestamp() - start;
                if (hasAllocations) allocations[stage] += GC.GetAllocatedBytesForCurrentThread() - allocated;
                calls[stage]++;
            }
        }

        internal static Scope Measure(BenchStage stage) => new Scope(stage);

        internal static void Hit(WorldSource source, WorldStep step, long count = 1)
        {
            if (Enabled) events[(int)source, (int)step] += count;
        }

        internal sealed class Snapshot
        {
            internal long[] calls, ticks, allocations;
            internal long[,] events;
        }

        internal static Snapshot Capture() => new Snapshot
        {
            calls = (long[])calls.Clone(), ticks = (long[])ticks.Clone(), allocations = (long[])allocations.Clone(),
            events = (long[,])events.Clone()
        };

        internal static object Report(Snapshot end, Snapshot start = null)
        {
            var timing = new Dictionary<string, object>();
            foreach (BenchStage s in Enum.GetValues(typeof(BenchStage)))
            {
                int i = (int)s;
                long n = end.calls[i] - (start?.calls[i] ?? 0);
                timing[s.ToString()] = new Dictionary<string, object>
                {
                    ["calls"] = n,
                    ["milliseconds"] = n > 0 ? (end.ticks[i] - (start?.ticks[i] ?? 0)) * 1000.0 / Stopwatch.Frequency : (double?)null,
                    ["managedAllocatedBytes"] = n > 0 && hasAllocations ? (long?)(end.allocations[i] - (start?.allocations[i] ?? 0)) : null
                };
            }
            var work = new Dictionary<string, object>();
            foreach (WorldSource source in Enum.GetValues(typeof(WorldSource)))
            {
                var steps = new Dictionary<string, object>();
                foreach (WorldStep step in Enum.GetValues(typeof(WorldStep)))
                    steps[step.ToString()] = end.events[(int)source, (int)step] - (start?.events[(int)source, (int)step] ?? 0);
                work[source.ToString()] = steps;
            }
            return new Dictionary<string, object> { ["stages"] = timing, ["worldEvents"] = work };
        }
    }

    // Минимальная запись JSON с явным null для недоступных измерений.
    internal static class BenchJson
    {
        internal static string Encode(object value)
        {
            var b = new StringBuilder(); Write(b, value); return b.ToString();
        }

        static void Write(StringBuilder b, object value)
        {
            if (value == null) { b.Append("null"); return; }
            if (value is string s)
            {
                b.Append('"');
                foreach (char c in s)
                {
                    if (c == '"' || c == '\\') b.Append('\\').Append(c);
                    else if (c < 32) b.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else b.Append(c);
                }
                b.Append('"'); return;
            }
            if (value is System.Collections.IDictionary d)
            {
                b.Append('{'); bool first = true;
                foreach (System.Collections.DictionaryEntry entry in d)
                { if (!first) b.Append(','); first = false; Write(b, entry.Key.ToString()); b.Append(':'); Write(b, entry.Value); }
                b.Append('}'); return;
            }
            if (value is System.Collections.IEnumerable list)
            {
                b.Append('['); bool first = true;
                foreach (object item in list) { if (!first) b.Append(','); first = false; Write(b, item); }
                b.Append(']'); return;
            }
            if (value is bool flag) { b.Append(flag ? "true" : "false"); return; }
            if (value is double number && (double.IsNaN(number) || double.IsInfinity(number)) ||
                value is float single && (float.IsNaN(single) || float.IsInfinity(single))) { b.Append("null"); return; }
            b.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
        }
    }
}

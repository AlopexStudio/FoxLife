using System;
using System.IO;
using System.Runtime.InteropServices;
using FoxLife;
using UnityEngine;

public static class FoxLifePublicationTests
{
    // В порядке записи -worldbake. Манифест замыкает комплект.
    static readonly string[] Files =
    {
        "height.bin", "zone.bin", "build.bin", WorldFile.GeometryFile, WorldFile.FoliageFile, "ground.bin", "plants.bin",
        "town.foxtown", "town_items.json", TownScene.FileName, "world.json"
    };

    sealed class InterruptedWrite : IOException { }

    public static void Register(string fixtures, Action<string, Action> test)
    {
        string cases = Path.Combine(fixtures, "publication");
        string previous = WorldFile.ActiveGeneration(WorldFile.Dir);
        string candidateRoot = Path.Combine(fixtures, "maps", "complete");
        string candidate = WorldFile.ActiveGeneration(candidateRoot);
        string candidateDir = Path.Combine(candidateRoot, WorldFile.Generations, candidate);

        test("publication.first", () =>
        {
            string root = Path.Combine(cases, "first");
            Require(Publish(root, candidateDir) == candidate, "Первое поколение не опубликовано.");
            CheckActive(root, candidate);
        });
        test("publication.success", () =>
        {
            string root = Seed("success");
            Require(Publish(root, candidateDir) == candidate, "Новое поколение не опубликовано.");
            CheckActive(root, candidate);
            CheckPrevious(root);
        });
        foreach (string file in new[] { "height.bin", "ground.bin", "world.json", WorldFile.GeometryFile, WorldFile.FoliageFile, TownScene.FileName })
        {
            test("publication.interrupt-" + file, () =>
            {
                string root = Seed("interrupt-" + Path.GetFileNameWithoutExtension(file));
                Expect<InterruptedWrite>(() => Publish(root, candidateDir, (name, stream) =>
                {
                    if (name != file) return;
                    byte[] partial = File.ReadAllBytes(Path.Combine(candidateDir, name));
                    stream.Write(partial, 0, partial.Length / 2);
                    stream.Flush();
                    CheckActive(root, previous);
                    throw new InterruptedWrite();
                }));
                CheckActive(root, previous);
                Require(!Directory.Exists(Path.Combine(root, WorldFile.Generations, candidate)),
                    "Частично записанное поколение попало в generations.");
            });
        }
        test("publication.after-validation", () =>
        {
            string root = Seed("after-validation");
            Expect<InterruptedWrite>(() => Publish(root, candidateDir, afterValidation: () =>
            {
                CheckActive(root, previous);
                throw new InterruptedWrite();
            }));
            CheckActive(root, previous);
        });
        test("publication.switch-blocked", () =>
        {
            string root = Seed("switch-blocked");
            // В Windows отсутствие FileShare.Delete запрещает замену открытого указателя.
            using (File.Open(Path.Combine(root, WorldFile.ActiveFile), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var error = Expect<IOException>(() => Publish(root, candidateDir));
                Require(error.Message.Contains("не удалось переключить"), error.Message);
                CheckActive(root, previous);
            }
            CheckActive(root, previous);
        });
        test("publication.corrupt-candidate", () =>
        {
            string root = Seed("corrupt-candidate");
            string invalid = Path.Combine(fixtures, "maps", "corrupt-town-items");
            string badId = WorldFile.ActiveGeneration(invalid);
            var error = Expect<InvalidDataException>(() =>
                Publish(root, Path.Combine(invalid, WorldFile.Generations, badId)));
            Require(error.Message.StartsWith("town_items.json", StringComparison.Ordinal), error.Message);
            Require(!Directory.Exists(Path.Combine(root, WorldFile.Generations, badId)),
                "Повреждённое поколение попало в generations.");
            CheckActive(root, previous);
        });
        test("publication.retry", () =>
        {
            string root = Seed("retry");
            Expect<InterruptedWrite>(() => Publish(root, candidateDir, afterValidation: () => throw new InterruptedWrite()));
            CheckActive(root, previous);
            Require(Publish(root, candidateDir) == candidate, "Повтор не опубликовал поколение.");
            CheckActive(root, candidate);
            CheckPrevious(root);
        });

        string Seed(string name)
        {
            string root = Path.Combine(cases, name);
            string source = Path.Combine(WorldFile.Dir, WorldFile.Generations, previous);
            Require(Publish(root, source) == previous && previous != candidate,
                "Нужны два разных, заведомо исправных поколения.");
            return root;
        }

        void CheckPrevious(string root) =>
            WorldFile.ValidateGeneration(root, previous);
    }

    // Отдельный процесс завершается без раскрутки стека и без finally издателя.
    public static void ExitDuringWrite()
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "-foxfixtures");
        if (i < 0 || i + 1 >= args.Length) throw new ArgumentException("Укажите -foxfixtures.");
        string fixtures = args[i + 1];
        string root = Path.Combine(fixtures, "publication", "abrupt-exit");
        string previous = WorldFile.ActiveGeneration(WorldFile.Dir);
        Publish(root, Path.Combine(WorldFile.Dir, WorldFile.Generations, previous));
        string candidateRoot = Path.Combine(fixtures, "maps", "complete");
        string source = Path.Combine(candidateRoot, WorldFile.Generations, WorldFile.ActiveGeneration(candidateRoot));
        Publish(root, source, (name, stream) =>
        {
            if (name != "ground.bin") return;
            stream.WriteByte(0);
            ((FileStream)stream).Flush(true);
            Debug.Log("FoxLife test publication.abrupt-exit: частичный ground.bin записан, завершение с кодом 72.");
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            if (!TerminateProcess(self.Handle, 72))
                throw new IOException("Windows не завершила тестовый процесс.");
        });
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool TerminateProcess(IntPtr process, uint exitCode);

    static string Publish(string root, string source, Action<string, Stream> beforeWrite = null,
        Action afterValidation = null) =>
        WorldFile.Publish(root, writer =>
        {
            foreach (string file in Files)
                writer.Write(file, File.ReadAllBytes(Path.Combine(source, file)));
        }, beforeWrite, afterValidation);

    static void CheckActive(string root, string expected)
    {
        Require(WorldFile.ActiveGeneration(root) == expected, "Указатель активного поколения изменился неожиданно.");
        WorldFile.ValidateActive(root);
    }

    static T Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T error) { return error; }
        throw new InvalidOperationException($"Ожидался контролируемый отказ {typeof(T).Name}.");
    }

    static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }
}

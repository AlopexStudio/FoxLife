using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace FoxLife
{
    public static partial class WorldFile
    {
        public const string ActiveFile = "active.txt";
        public const string Generations = "generations";

        // Имя поколения — SHA-256 его манифеста. В манифесте хеши всех остальных файлов.
        public static string ActiveGeneration(string root)
        {
            try
            {
                using var input = new FileStream(Path.Combine(root, ActiveFile), FileMode.Open,
                    FileAccess.Read, FileShare.Read | FileShare.Delete);
                using var reader = new BinaryReader(input);
                byte[] bytes = reader.ReadBytes(66);
                Require(bytes.Length == 65 && bytes[64] == 10, "Неверный формат указателя поколения.");
                string generation = Encoding.ASCII.GetString(bytes, 0, 64);
                Require(IsGeneration(generation), "Неверный идентификатор поколения.");
                return generation;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)
            {
                string reason = e is FileNotFoundException || e is DirectoryNotFoundException
                    ? "Указатель активного поколения отсутствует."
                    : e is InvalidDataException ? e.Message : "Не удалось прочитать указатель поколения.";
                throw new InvalidDataException($"{ActiveFile} — {reason} Восстановите карту явной командой -worldrestore.", e);
            }
        }

        static bool IsGeneration(string id)
        {
            if (id == null || id.Length != 64) return false;
            foreach (char c in id)
                if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) return false;
            return true;
        }

        static Map ReadGeneration(string root, string id)
        {
            Require(IsGeneration(id), "Имя поколения должно быть SHA-256 манифеста.");
            return ReadMap(Path.Combine(root, Generations, id), id);
        }

        public static string ValidateActive(string root)
        {
            string id = ActiveGeneration(root);
            ReadGeneration(root, id);
            return id;
        }

        public static void ValidateGeneration(string root, string id) => ReadGeneration(root, id);

        // Каждый файл целиком записывается и сбрасывается на диск до проверки и переключения.
        public sealed class GenerationWriter
        {
            internal readonly string DirectoryPath;
            readonly Action<string, Stream> beforeWrite;

            internal GenerationWriter(string path, Action<string, Stream> beforeWrite)
            {
                DirectoryPath = path;
                this.beforeWrite = beforeWrite;
            }

            internal void Write(string name, Action<Stream> write)
            {
                Require(name == Path.GetFileName(name), "Ожидается имя файла карты без пути.");
                using var output = new FileStream(Path.Combine(DirectoryPath, name), FileMode.CreateNew,
                    FileAccess.Write, FileShare.None);
                beforeWrite?.Invoke(name, output);
                write(output);
                output.Flush(true);
            }

            public void Write(string name, byte[] bytes) => Write(name, stream => stream.Write(bytes, 0, bytes.Length));
            internal void Write(string name, string text) => Write(name, Encoding.UTF8.GetBytes(text));
        }

        public static string Publish(string root, Action<GenerationWriter> write,
            Action<string, Stream> beforeWrite = null, Action afterValidation = null)
        {
            Directory.CreateDirectory(root);
            string staging = Path.Combine(root, ".stage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                write(new GenerationWriter(staging, beforeWrite));
                string id = ManifestHash(staging);
                ReadMap(staging, id);

                string generations = Path.Combine(root, Generations);
                Directory.CreateDirectory(generations);
                string target = Path.Combine(generations, id);
                try { Directory.Move(staging, target); }
                catch (IOException) when (Directory.Exists(target))
                {
                    // Одно и то же содержимое можно публиковать повторно или одновременно.
                    ReadGeneration(root, id);
                }

                afterValidation?.Invoke();
                SwitchActive(root, id);
                return id;
            }
            finally
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    Debug.LogWarning($"FoxLife: временная карта осталась в {staging}. {e.Message}");
                }
            }
        }

        public static void Restore(string root, string id)
        {
            ReadGeneration(root, id);
            SwitchActive(root, id);
        }

        static void SwitchActive(string root, string id)
        {
            string pending = Path.Combine(root, ".active-" + Guid.NewGuid().ToString("N") + ".tmp");
            string active = Path.Combine(root, ActiveFile);
            try
            {
                byte[] pointer = Encoding.ASCII.GetBytes(id + "\n");
                using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(pointer, 0, pointer.Length);
                    output.Flush(true);
                }
                // Один rename в пределах каталога. Не разрешаем операции через копирование.
                const uint replaceExisting = 1, writeThrough = 8;
                if (!MoveFileExW(pending, active, replaceExisting | writeThrough))
                    throw new IOException($"{ActiveFile} — не удалось переключить поколение.",
                        new Win32Exception(Marshal.GetLastWin32Error()));
            }
            finally
            {
                try { File.Delete(pending); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    Debug.LogWarning($"FoxLife: временный указатель остался в {pending}. {e.Message}");
                }
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool MoveFileExW(string source, string destination, uint flags);

        internal static bool RunRestoreCommand()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-worldrestore");
            if (i < 0) return false;
            try
            {
                if (i + 2 >= args.Length || BakeMode)
                    throw new ArgumentException("Укажите -worldrestore <папка карты> <поколение> отдельной командой.");
                Restore(args[i + 1], args[i + 2]);
                Debug.Log($"FoxLife: восстановлено поколение {args[i + 2]}.");
                Application.Quit();
            }
            catch (Exception e)
            {
                Debug.LogError($"FoxLife: ошибка восстановления карты. {e}");
                Application.Quit(1);
            }
            return true;
        }
    }
}

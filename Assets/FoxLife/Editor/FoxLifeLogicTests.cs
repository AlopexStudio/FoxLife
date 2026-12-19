using System;
using System.IO;
using FoxLife;
using UnityEditor;
using UnityEngine;

/// <summary>Проверки логики из редактора без сцены, рендера и пользовательских сохранений.</summary>
public static class FoxLifeLogicTests
{
    public static void Run()
    {
        int failures = 0, checks = 0;
        Test("names.suffix", () =>
        {
            Require(Names.DefaultForm("Лисичка 12", NameCase.Dative) == "Лисичке 12", "Число после имени сохраняется.");
            Require(Names.DefaultForm("Чэнь", NameCase.Instrumental) == "Чэнь", "Несклоняемое имя сохраняется.");
        });
        Test("navigation.wall", () =>
        {
            var grid = new GridMap(-1, 0, 3, 1);
            var from = new Vector2Int(-1, 0);
            var to = new Vector2Int(1, 0);
            Require(grid.FindPath(from, to)?.Count == 2, "Открытый проход из двух шагов.");
            grid.SetWallX(0, 0, true, true);
            Require(grid.FindPath(from, to) == null, "Стена перекрывает узкий проход.");
            grid.SetWallX(0, 0, false, true);
            Require(grid.FindPath(from, to)?.Count == 2, "Через открытый проём снова можно пройти.");
        });
        Test("navigation.diagonal", () =>
        {
            var grid = new GridMap(0, 0, 2, 2);
            grid.SetNoFloor(Vector2Int.right, true);
            grid.SetNoFloor(Vector2Int.up, true);
            Require(grid.FindPath(Vector2Int.zero, Vector2Int.one) == null, "Диагональ не срезает угол без пола.");
            grid.SetNoFloor(Vector2Int.up, false);
            Require(grid.FindPath(Vector2Int.zero, Vector2Int.one)?.Count == 2, "В обход открытой клетки два шага.");
        });
        Test("save.legacy-name-want-json", () =>
        {
            const string json = "{\"version\":12,\"foxes\":[" +
                "{\"id\":\"target\",\"name\":\"Рыжик\",\"nameOverrides\":[\"Рыжи\"]}," +
                "{\"id\":\"owner\",\"name\":\"Шишка\",\"wants\":[{\"id\":\"talk\",\"arg\":\"Рыжик\",\"text\":\"Поболтать: Рыжик\",\"points\":120}]}]}";
            var save = JsonUtility.FromJson<SaveGame>(json);
            var want = save.foxes[1].wants[0];
            Require(save.foxes[0].nameOverrides[0] == "Рыжи", "Ручной падеж прочитан из JSON.");
            Require(want.arg == "Рыжик" && string.IsNullOrEmpty(want.targetFoxId) && want.points == 120,
                "Старый формат желания хранит имя без ID.");
            Require(want.DisplayText == "Поговорить с Рыжиком", "Старое желание отображается без загруженного мира.");
        });

        Test("town.geometry.materials", () =>
        {
            var a = new GameObject("А"); var b = new GameObject("Б");
            try
            {
                var x = a.AddComponent<Styleable>(); var y = b.AddComponent<Styleable>();
                x.displayName = "А"; y.displayName = "Б";
                x.AddPart("Дерево", StyleData.Make("Гладкий", "#AABBCC"));
                y.AddPart("Дерево", StyleData.Make("Гладкий", "#AABBCC"));
                var grid = new Voxelizer.BakedGrid { nx = 2, ny = 1, nz = 1, size = 0.0625f, cells = new byte[] { 1, 1 } };
                Voxelizer.RestoreGrid(x, grid); Voxelizer.RestoreGrid(y, grid);
                Require(x.parts[0].mat != y.parts[0].mat, "Материалы экземпляров независимы.");
                Require(a.GetComponentInChildren<MeshFilter>().sharedMesh == b.GetComponentInChildren<MeshFilter>().sharedMesh, "Сетка разделяется.");
                var before = y.Get(0).c1; x.SetStyle(0, StyleData.Make("Гладкий", "#EE0011"));
                Require(y.Get(0).c1 == before && a.GetComponentInChildren<MeshCollider>() != null, "Перекраска и коллизия.");
            }
            finally { UnityEngine.Object.DestroyImmediate(a); UnityEngine.Object.DestroyImmediate(b); }
        });
        Test("town.geometry.invalid-part", () =>
        {
            var d = new TownScene.Data();
            d.styles.Add(new TownScene.Style { parts = new[] { new TownScene.Part { name = "Часть" } } });
            d.nodes.Add(new TownScene.Node { style = 0, part = 1 });
            bool rejected = false;
            try { TownScene.Validate(d, Array.Empty<Voxelizer.BakedGrid>()); } catch (InvalidDataException) { rejected = true; }
            Require(rejected, "Отсутствующая часть отвергается.");
        });

        Test("map.mode", () =>
        {
            Require(WorldFile.FindBakeOutput(new[] { "FoxLife.exe" }) == null, "Обычная игра требует карту.");
            Require(WorldFile.FindBakeOutput(new[] { "FoxLife.exe", "-nomap" }) == null, "Старый ключ не включает генерацию.");
            Require(WorldFile.FindBakeOutput(new[] { "FoxLife.exe", "-worldbake", "-foxmap" }) == null, "Запеканию нужна папка.");
            Require(WorldFile.FindBakeOutput(new[] { "FoxLife.exe", "-worldbake", "черновик карты" }) == "черновик карты",
                "Запекание явно включает генерацию.");
        });

        var args = Environment.GetCommandLineArgs();
        int fixturesArg = Array.IndexOf(args, "-foxfixtures");
        if (fixturesArg >= 0)
        {
            Test("map.fixtures-path", () => Require(fixturesArg + 1 < args.Length, "Укажите папку фикстур."));
            if (fixturesArg + 1 < args.Length)
            {
                string maps = Path.Combine(args[fixturesArg + 1], "maps");
                Test("map.complete", () => WorldFile.ValidateActive(Path.Combine(maps, "complete")));
                Test("map.empty-layers", () => WorldFile.ValidateActive(Path.Combine(maps, "empty-layers")));
                Reject("missing-manifest", "world.json", "отсутствует");
                Reject("missing-binary", "zone.bin", "отсутствует");
                Reject("truncated-height", "height.bin", "Контрольная сумма");
                Reject("corrupt-ground", "ground.bin");
                Reject("wrong-grid-size", "zone.bin", "длиннее");
                Reject("legacy-format", "world.json", "Несовместимая версия");
                Reject("bad-dimensions", "world.json", "границы острова");
                Reject("missing-layer", "world.json", "valleyStreets");
                Reject("bad-reference", "world.json", "линию трамвая");
                Reject("missing-town-items", "town_items.json", "отсутствует");
                Reject("corrupt-town-items", "town_items.json", "расходится");
                Reject("truncated-town-items", "town_items.json", "Контрольная сумма");
                Reject("bad-manifest-hash", "world.json", "Контрольная сумма");
                Reject("missing-pointer", WorldFile.ActiveFile, "отсутствует");
                Reject("bad-pointer", WorldFile.ActiveFile, "указателя");
                Reject("missing-generation", "world.json", "отсутствует");
                Reject("missing-geometry", WorldFile.GeometryFile, "отсутствует");
                Reject("truncated-geometry", WorldFile.GeometryFile, "Контрольная сумма");
                Reject("corrupt-geometry", WorldFile.GeometryFile, "материал");
                Reject("corrupt-geometry-stream", WorldFile.GeometryFile, "поток сжатых данных");
                Reject("bad-town-edges", TownScene.FileName, "Число объектов долины");
                Reject("missing-foliage", WorldFile.FoliageFile, "отсутствует");
                Reject("truncated-foliage", WorldFile.FoliageFile, "Контрольная сумма");
                Reject("corrupt-foliage", WorldFile.FoliageFile);
                Reject("bad-foliage-plant-binding", WorldFile.FoliageFile);
                Reject("bad-foliage-mesh-checksum", WorldFile.FoliageFile);
                Reject("changed-plants", WorldFile.FoliageFile);
                Reject("bad-geometry-reference", WorldFile.GeometryFile, "Неверная ссылка");
                Reject("bad-polygon-mesh-size", WorldFile.GeometryFile, "размер блока полигонального меша");
                Reject("bad-polygon-mesh-checksum", WorldFile.GeometryFile, "Контрольная сумма полигонального меша");
                Reject("bad-polygon-mesh-index", WorldFile.GeometryFile, "Индекс полигонального меша");
                Reject("bad-component-quaternion", "world.json", "Кватернион функционального компонента");
                Reject("bad-component-parent-part", "world.json", "принадлежит другой части модели");
                Reject("bad-model-child-fraction", "world.json", "Индекс дочерней части модели должен быть целым");
                Reject("bad-model-child-multiple-parent", "world.json", "больше одного родителя");
                Reject("bad-model-child-cycle", "world.json", "Циклическая связь дочерних частей модели");
                Reject("house-recipe", "world.json", "Рецепт статической постройки");
                FoxLifePublicationTests.Register(args[fixturesArg + 1], Test);

                void Reject(string name, string file, string detail = null) => Test("map." + name, () =>
                {
                    try { WorldFile.ValidateActive(Path.Combine(maps, name)); }
                    catch (InvalidDataException e)
                    {
                        Require(e.Message.StartsWith(file, StringComparison.Ordinal) &&
                                (detail == null || e.Message.Contains(detail)), e.Message);
                        return;
                    }
                    throw new InvalidOperationException("Повреждённая карта ошибочно принята.");
                });
            }
        }

        Debug.Log($"FoxLife: изолированные тесты завершены, провалено {failures} из {checks}.");
        if (Application.isBatchMode) EditorApplication.Exit(failures == 0 ? 0 : 1);

        void Test(string id, Action check)
        {
            checks++;
            try
            {
                check();
                Debug.Log($"FoxLife test {id} [passed]");
            }
            catch (Exception ex)
            {
                failures++;
                Debug.LogError($"FoxLife test {id} [failed] {ex}");
            }
        }
    }

    static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }
}

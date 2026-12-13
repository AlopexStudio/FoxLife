using System;
using FoxLife;
using UnityEditor;
using UnityEngine;

/// <summary>Проверки логики из редактора без сцены, рендера и пользовательских сохранений.</summary>
public static class FoxLifeLogicTests
{
    public static void Run()
    {
        int failures = 0;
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

        Debug.Log($"FoxLife: изолированные тесты завершены, провалено {failures} из 4.");
        if (Application.isBatchMode) EditorApplication.Exit(failures == 0 ? 0 : 1);

        void Test(string id, Action check)
        {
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

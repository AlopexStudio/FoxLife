using System.Collections;
using System.IO;
using UnityEngine;

namespace FoxLife
{
    public partial class AutoShots
    {
        const string TargetName = "Рыжик";
        const string ManualGenitive = "Рыжи";
        const string LegacyWantText = "Поболтать: Рыжик";

        IEnumerator CheckCasUndo(Game g, Fox fox)
        {
            var previous = g.selected;
            g.Select(fox);
            string originalName = fox.foxName;
            var originalForms = fox.nameOverrides;
            int openness = fox.pers.v[0];
            fox.nameOverrides = new[] { "Пробная форма", null, null, null, null };

            int before = CasRepaintFrame;
            yield return new WaitForSecondsRealtime(1f);
            bool drewBefore = CasRepaintFrame != before;
            g.ClearUndo();
            fox.Rename(originalName == "Проверка" ? "Вторая проверка" : "Проверка");
            fox.pers.v[0] = openness >= 9 ? 1 : 10;
            Expect("cas.rename-resets-forms", fox.foxName != originalName &&
                fox.NameIn(NameCase.Genitive) != "Пробная форма", "Переименование сбрасывает ручную форму прежнего имени.");

            before = CasRepaintFrame;
            yield return new WaitForSecondsRealtime(1f);
            bool drewAfter = CasRepaintFrame != before;
            bool canUndo = g.CanUndo;
            if (canUndo) g.Undo();
            string result = $"Режим {g.mode}, экран {g.ui.screen}, перерисовка до/после {drewBefore}/{drewAfter}, " +
                $"CanUndo={canUndo}, имя {fox.foxName}, открытость {fox.pers.v[0]}.";
            if ((!drewBefore || !drewAfter) && g.mode == Mode.Create && g.ui.screen == GameUI.MenuScreen.None)
                Skip("cas.undo", "Нет перерисовки панели редактора для снимка истории. " + result);
            else Expect("cas.undo", canUndo && fox.foxName == originalName && fox.pers.v[0] == openness &&
                fox.NameIn(NameCase.Genitive) == "Пробная форма", result);

            // Состояние семьи после пробы не зависит от того, сработала ли отмена.
            fox.Rename(originalName);
            fox.nameOverrides = originalForms;
            fox.pers.v[0] = openness;
            g.Select(previous);
        }

        bool PrepareSaveChecks(Game g, Fox target, Fox owner)
        {
            if (!Expect("save.preconditions", target != owner && g.foxes.Contains(target) && g.foxes.Contains(owner) &&
                !string.IsNullOrEmpty(target.id) && !string.IsNullOrEmpty(owner.id) && target.id != owner.id &&
                target.foxName == TargetName && target.NameIn(NameCase.Genitive) == ManualGenitive &&
                g.foxes.FindAll(f => f != null && f.foxName == TargetName).Count == 1,
                "Рыжик единственный, ручная форма задана, желание принадлежит другой лисичке."))
                return false;

            owner.wants.RemoveAll(w => w.id == "talk");
            owner.wants.Add(new Want { id = "talk", arg = TargetName, text = LegacyWantText, points = 120 });
            return true;
        }

        bool CheckSavedRecords(string targetId, string ownerId)
        {
            var save = JsonUtility.FromJson<SaveGame>(File.ReadAllText(SaveSystem.PathToSave));
            var target = save?.foxes?.Find(f => f.id == targetId);
            var wants = save?.foxes?.Find(f => f.id == ownerId)?.wants?.FindAll(w => w.id == "talk");
            var want = wants?.Count == 1 ? wants[0] : null;
            return Expect("save.fixture-data", target?.name == TargetName &&
                target.nameOverrides?.Length > 0 && target.nameOverrides[0] == ManualGenitive &&
                want?.arg == TargetName && string.IsNullOrEmpty(want.targetFoxId) && want.text == LegacyWantText && want.points == 120,
                "На диске записаны ручная форма Рыжика и старое желание с именем адресата без ID.");
        }

        void CheckLoadedRecords(Game g, string targetId, string ownerId)
        {
            var target = g.foxes.Find(f => f.id == targetId);
            Expect("save.manual-name", target?.foxName == TargetName && target.NameIn(NameCase.Genitive) == ManualGenitive,
                $"Имя и родительный падеж после загрузки: {target?.foxName}, {target?.NameIn(NameCase.Genitive)}.");
            var want = g.foxes.Find(f => f.id == ownerId)?.wants.Find(w => w.id == "talk");
            Expect("save.legacy-want", want?.targetFoxId == targetId && want.Target == target && target != null &&
                want.DisplayText == "Поговорить с Рыжиком" && want.points == 120,
                $"Желание после миграции: адресат {want?.targetFoxId}, текст «{want?.DisplayText}», очки {want?.points}.");
        }
    }
}

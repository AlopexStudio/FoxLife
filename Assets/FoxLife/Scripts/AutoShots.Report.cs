using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace FoxLife
{
    public partial class AutoShots
    {
        const string PendingCheck = "Сценарий ещё не дошёл до проверки.";

        [Serializable]
        sealed class Assertion
        {
            public string id;
            public string status = "skipped";
            public string detail = PendingCheck;
        }

        [Serializable]
        sealed class RunReport
        {
            public int schemaVersion = 1;
            public bool completed;
            public string termination = "running";
            public int runtimeErrors;
            public int unreportedChecks;
            public Assertion[] checks;
        }

        static readonly string[] CheckIds =
        {
            "report.self-test", "visual.title-frame", "names.ryzhik", "names.default-forms", "weather.storm",
            "social.menu-labels", "social.action-cases", "social.action-forms", "career.case",
            "cas.rename-resets-forms", "cas.undo", "build.sale-undo", "style.undo",
            "save.preconditions", "save.write", "save.fixture-data", "map.title-replay", "save.reload", "save.lot-name",
            "save.camera", "save.manual-name", "save.legacy-want", "camera.legacy-fallback",
            "move.empty-lot-grant", "move.success", "move.empty-house-grant",
            "room.move-plan", "room.move-contents", "room.stretch-plan", "room.stretch-area",
            "room.stretch-undo", "room.stretch-redo", "build.centered-openings", "build.interior-arch",
            "build.footpath", "build.quick-entry", "build.eyedropper",
            "rug.mount", "rug.support", "rug.preference", "rug.walls-down", "rug.walls-up",
            "walls.up", "walls.auto", "walls.down", "save.second-slot", "save.valley-reload",
            "baked.editable-props-no-recipes", "baked.editable-props-no-recipes-stayed",
            "baked.town-no-recipes", "baked.town-furniture", "baked.town-upper-slots", "baked.town-materials",
            "baked.town-voxel-materials", "baked.town-layout-match", "baked.town-saved-layout",
            "baked.town-lot-edit", "baked.town-street-transform", "baked.town-save-reload", "baked.town-partial-edit", "baked.town-edited-support",
            "baked.town-outside-save", "baked.town-interactions", "save.legacy-layout",
            "baked.static-landmarks-no-recipes", "baked.static-landmarks-no-recipes-stayed",
            "baked.editable-prop-counts", "baked.editable-prop-style-isolation",
            "baked.street-lamp-night-light", "baked.campsite-night-firelight",
            "baked.campsite-tent-geometry-position", "baked.windmill-axis-and-rotation",
            "baked.windmill-wing-style-isolation",
            "baked.valley-shared-geometry-and-ids", "baked.valley-shared-grid",
            "baked.valley-variants-and-placement", "baked.valley-editor-links-and-materials", "baked.valley-excluded-recipes",
            "baked.valley-shared-mesh-independent-material", "baked.valley-save-compatibility", "baked.valley-lot-edits",
            "foliage.prototypes", "foliage.far-tiles", "foliage.far-filter", "foliage.near-tile", "foliage.no-capture",
            "voxelizer.style-part-index-order", "baked.editable-prop-ray-selection",
            "baked.sky-islet-waterfall-motion", "baked.bridge-walkability", "baked.lighthouse-components", "baked.crystal-light"
        };

        RunReport report;
        bool reportDirty;
        float nextReportAttempt;
        internal static int CasRepaintFrame;

        void StartReport()
        {
            report = new RunReport { checks = CheckIds.Select(id => new Assertion { id = id }).ToArray() };
            QueueReport();
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-foxshots-force-failure") >= 0)
                Expect("report.self-test", false, "Запрошен намеренный провал для проверки отчёта.");
            else Skip("report.self-test", "Параметр -foxshots-force-failure не задан.");
        }

        void QueueReport() => reportDirty = true;

        void LateUpdate()
        {
            if (!reportDirty || Time.realtimeSinceStartup < nextReportAttempt) return;
            nextReportAttempt = Time.realtimeSinceStartup + 0.25f;
            reportDirty = !PublishReport("report.json", out _);
        }

        bool PublishReport(string name, out string error)
        {
            string path = Path.Combine(dir, name);
            string tmp = path + ".tmp";
            try
            {
                File.WriteAllText(tmp, JsonUtility.ToJson(report, true));
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
                error = null;
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                error = ex.Message;
                return false;
            }
        }

        void SetResult(string id, string status, string detail)
        {
            var check = Array.Find(report.checks, item => item.id == id);
            if (check == null || check.detail != PendingCheck)
                throw new InvalidOperationException("Неизвестная или повторная проверка: " + id);
            check.status = status;
            check.detail = detail;
            log.WriteLine($"ПРОВЕРКА {id} [{status}] {detail}");
            QueueReport();
        }

        bool Expect(string id, bool ok, string detail)
        {
            SetResult(id, ok ? "passed" : "failed", detail);
            return ok;
        }

        void Skip(string id, string reason) => SetResult(id, "skipped", reason);

        void SkipGroup(string reason, params string[] ids)
        {
            foreach (string id in ids) Skip(id, reason);
        }

        void SkipAfterStretch(string reason) => SkipGroup(reason, "room.stretch-area", "room.stretch-undo", "room.stretch-redo",
            "build.centered-openings", "build.interior-arch", "build.footpath", "build.quick-entry", "build.eyedropper",
            "rug.mount", "rug.support", "rug.preference", "rug.walls-down", "rug.walls-up");

        void FinishReport(bool completed, string termination)
        {
            report.completed = completed;
            report.termination = termination;
            foreach (var check in report.checks)
                if (check.detail == PendingCheck)
                {
                    if (completed) report.unreportedChecks++;
                    check.detail = completed ? "Сценарий завершился без результата проверки." : termination;
                }
            reportDirty = false;
            bool published = PublishReport("report.json", out string error);
            if (!published)
            {
                log.WriteLine("Не удалось заменить report.json: " + error);
                published = PublishReport("report.final.json", out error);
                log.WriteLine(published ? "Итог сохранён в report.final.json." : "Не удалось записать итоговый отчёт: " + error);
            }
            Application.Quit(!published || !completed || report.runtimeErrors > 0 || report.unreportedChecks > 0 ||
                Array.Exists(report.checks, c => c.status == "failed") ? 1 : 0);
        }
    }
}

# Проверки FoxLife

## Сборка и автотест

```powershell
& 'D:\Unity\6000.5.5f1\Editor\Unity.exe' -batchmode -quit `
  -projectPath 'D:\UnityProject\FoxLife' -executeMethod FoxLifeSetup.BuildWindows `
  -logFile 'D:\FoxLife-tests\build.log'
```

В журнале нужна строка `FoxLife: build result Succeeded, errors: 0`. Сборка проверяет активное поколение карты и его копию.

```powershell
& .\Build\FoxLife\FoxLife.exe -screen-width 1600 -screen-height 900 `
  -screen-fullscreen 0 -foxshots 'D:\FoxLife-tests\shots-new'
```

Используйте новую папку. Автотест пишет отдельное сохранение, `run.log`, снимки и машинный отчёт. Проверьте итоговые ошибки и пропуски, строки `Exception` и `[Error]`, затем просмотрите относящиеся к правкам снимки.

## Производительность и статический мир

Методика, команды, ограничения счётчиков и результаты `-foxbench` находятся в [BENCHMARKS.md](BENCHMARKS.md). Для проверки эталона единичных граней выполните команды из раздела «Эталоны сеток». Проверка использует данные карты и не меняет игру.

## Результаты 0.64

- Сборка Unity 6000.5.5f1 для Windows x64 завершилась успешно, ошибок 0. Журнал находится в `D:\FoxLife-tests\foxbench-build-2cbf.log`.
- AutoShots завершился с кодом 0. Прошли 63 проверки, 1 необязательная пропущена. `runtimeErrors=0`, `unreportedChecks=0`. Сохранено 159 снимков в `D:\FoxLife-tests\foxshots-064-bench-2cbf`. В `run.log` и журнале игрока нет `Exception` или `[Error]`. Титульный кадр и кадр городка просмотрены.
- Три строгих прогона `-foxbench` завершились успешно. Подтверждены разрешение 1600 × 900 и наличие вызовов отрисовки. Отчёты и покадровые данные находятся в `Benchmarks/0.64/release`.
- Проверка `meshing-faces.json` по выгрузке и три теста `test_bench_reference.py` прошли. Повторный экспорт совпал с сохранённой выборкой.

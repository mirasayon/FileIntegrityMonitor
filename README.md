# File Integrity Monitor (FIM)

Полноценный кроссплатформенный монитор целостности файлов для Windows и Linux.

FIM создаёт доверенный **baseline** — снимок файлов с SHA-256, размером, временем изменения и атрибутами — а затем сравнивает с ним текущее состояние. Он обнаруживает:

- создание файлов;
- удаление файлов;
- изменение содержимого;
- изменение метаданных;
- переименование или перемещение файла, если его содержимое не изменилось;
- проблемы чтения, недоступные каталоги и переполнение/ошибки watcher'а.

## Стек

- .NET 10 LTS, C#;
- Стандартные библиотеки, NuGet-пакетов нет;
- SHA-256 через `System.Security.Cryptography`;
- JSON baseline;
- JSON Lines audit-журнал с цепочкой SHA-256;
- `FileSystemWatcher` + периодическое полное сканирование.

## 1. Требования

Установите .NET 10 SDK и проверьте:

```bash
dotnet --version
```

Затем:

```bash
dotnet build FileIntegrityMonitor.sln
```

## 2. Быстрый запуск

Из корня репозитория:

```bash
dotnet run --project src/Fim -- init
```

Команда создаст:

- `fimconfig.json`;
- безопасный демонстрационный каталог `monitored/`;
- `.fim/baseline.json`;
- `.fim/audit.jsonl`.

Запустите монитор:

```bash
dotnet run --project src/Fim -- watch
```

В другом терминале создайте или измените файл в `monitored/`.

Разовая проверка:

```bash
dotnet run --project src/Fim -- scan
```

Проверка цепочки audit-журнала:

```bash
dotnet run --project src/Fim -- verify-log
```

## 3. Использование

### Шаг 1 — выбрать нужные объекты

Отредактируйте `fimconfig.json`. Можно указывать как каталоги, так и отдельные файлы.

### Шаг 2 — создать baseline в доверенном состоянии

Создавайте baseline только после проверки системы антивирусом/EDR и подтверждения, что конфигурация легитимна:

```bash
dotnet run --project src/Fim -- init --config fimconfig.json
```

Если baseline уже существует, его перестройка требует явного подтверждения:

```bash
dotnet run --project src/Fim -- baseline --force --config fimconfig.json
```

### Шаг 3 — мониторить

```bash
dotnet run --project src/Fim -- watch --config fimconfig.json
```

### Шаг 4 — расследовать изменения

Не принимайте изменения автоматически. Сначала определите:

- кто изменил файл;
- было ли изменение согласовано;
- соответствует ли новый хеш ожидаемой версии;
- нет ли признаков компрометации.

### Шаг 5 — принять только санкционированное состояние

```bash
dotnet run --project src/Fim -- scan --accept --config fimconfig.json
```

При наличии ошибок чтения принятие блокируется. `--force` существует для аварийного случая, но может создать неполный baseline.

## 4. Команды

| Команда | Назначение |
| --- | --- |
| `init` | Создать конфигурацию и первый baseline |
| `scan` | Сравнить текущее состояние с baseline |
| `scan --accept` | Принять текущее состояние как новый baseline |
| `watch` | Real-time события + периодические полные сверки |
| `baseline --force` | Перестроить baseline |
| `status` | Состояние baseline и проверка журнала |
| `verify-log` | Проверить hash chain `audit.jsonl` |

Коды возврата:

| Код | Значение |
| ---: | --- |
| `0` | Успех, изменений нет или состояние принято |
| `1` | Ошибка конфигурации, доступа или выполнения |
| `2` | Обнаружены изменения относительно baseline |
| `3` | Audit-журнал не прошёл проверку |
| `130` | Остановка через Ctrl+C |

Код `2` удобен для PowerShell, Bash, CI и SIEM-агентов.

## 5. Конфигурация

```json
{
  "schemaVersion": 1,
  "stateDirectory": ".fim",
  "periodicScanSeconds": 300,
  "debounceMilliseconds": 750,
  "maxHashRetries": 3,
  "hashRetryDelayMilliseconds": 150,
  "maxFileSizeBytes": 0,
  "detectMetadataChanges": true,
  "followSymbolicLinks": false,
  "globalExcludes": ["**/.git/**", "**/bin/**", "**/obj/**"],
  "targets": [
    {
      "path": "./monitored",
      "includeSubdirectories": true,
      "includes": ["**/*"],
      "excludes": ["**/*.log"]
    }
  ]
}
```

Поля:

- `stateDirectory` — baseline, lock-файл и audit-журнал. Каталог автоматически исключается из мониторинга;
- `periodicScanSeconds` — интервал полной сверки, минимум 5 секунд;
- `debounceMilliseconds` — задержка после последнего файлового события;
- `maxHashRetries` — повторное хеширование, если файл менялся во время чтения;
- `maxFileSizeBytes` — `0` без лимита;
- `detectMetadataChanges` — отслеживать `LastWriteTimeUtc` и атрибуты;
- `followSymbolicLinks` — по умолчанию `false`, чтобы исключить циклы и выход за границы дерева;
- `includes`, `excludes` — glob-паттерны с `*`, `?`, `**`.

Поддерживается раскрытие `%WINDIR%`, `%ProgramData%` и `~/...`.

## 6. Что хранится в baseline

Для каждого файла:

- нормализованный абсолютный путь;
- корень target;
- SHA-256;
- размер;
- UTC-время последней записи;
- файловые атрибуты.

Сам baseline имеет собственную SHA-256 контрольную сумму содержимого. Запись выполняется через временный файл с заменой.

## 7. Audit-журнал

`.fim/audit.jsonl` содержит одну JSON-запись на строку. Каждая запись хранит:

- монотонный `sequence`;
- время UTC;
- тип события;
- старый и новый путь/хеш/размер;
- хеш предыдущей записи;
- собственный SHA-256.

Это обнаруживает изменение, вставку и удаление записей внутри цепочки.
Это **tamper-evident**, а не tamper-proof: администратор или злоумышленник с доступом к каталогу состояния может переписать весь журнал,
а удаление хвоста требует внешнего якоря для надёжного обнаружения.
Для production отправляйте события в удалённый append-only SIEM/syslog и защищайте каталог ACL.

## 8. Публикация/билд проекта

Windows x64, автономный single-file:

```powershell
dotnet publish src/Fim/Fim.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true -o publish/win-x64
```

Linux x64:

```bash
dotnet publish src/Fim/Fim.csproj -c Release -r linux-x64 \
  --self-contained true -p:PublishSingleFile=true -o publish/linux-x64
```

## 9. Автозапуск Windows

Откройте PowerShell от администратора:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\scripts\install-windows-task.ps1
```

Скрипт публикует `fim.exe`, создаёт конфигурацию и регистрирует задачу от `SYSTEM` при старте ОС. Он не создаёт baseline автоматически — это намеренная защита.

После проверки конфигурации:

```powershell
& "$env:ProgramFiles\FileIntegrityMonitor\fim.exe" init `
  --config "$env:ProgramData\FileIntegrityMonitor\fimconfig.json"
Enable-ScheduledTask -TaskName "File Integrity Monitor"
Start-ScheduledTask -TaskName "File Integrity Monitor"
```

## 10. Автозапуск Linux/systemd

```bash
sudo ./scripts/install-systemd.sh
sudo nano /etc/fim/fimconfig.json
sudo /opt/file-integrity-monitor/fim init --config /etc/fim/fimconfig.json
sudo systemctl start fim
sudo systemctl status fim
journalctl -u fim -f
```

Unit использует hardening systemd и разрешает запись только в `/var/lib/fim`. Для production предпочтительнее отдельный сервисный аккаунт с точечными ACL, если root-доступ не нужен.

## 11. Smoke test

Linux/macOS:

```bash
./scripts/smoke-test.sh
```

Windows:

```powershell
.\scripts\smoke-test.ps1
```

Сценарий проверяет создание, принятие baseline, модификацию и целостность audit chain.

## 12. Модель угроз и ограничения

Этот проект хорошо обнаруживает изменения после создания доверенного baseline, но не является EDR/антивирусом.

Он не определяет автоматически, является ли изменение вредоносным.
Также он не гарантирует обнаружение злоумышленника, который получил те же или более высокие права, чем процесс FIM, и способен одновременно изменить файлы, baseline, бинарник и удалённые логи.

Для усиления:

- храните state на отдельном защищённом томе;
- ограничьте ACL;
- подпишите публикуемый бинарник;
- отправляйте события удалённо;
- запускайте FIM от отдельного аккаунта;
- включите OS auditing для каталога state;
- сопоставляйте события с change-management системой;
- используйте TPM/HSM или цифровую подпись для внешнего якорения baseline.

## Официальные материалы

- NIST CSRC, File Integrity Checking: [csrc.nist.gov/glossary/term/file_integrity_checking](https://csrc.nist.gov/glossary/term/file_integrity_checking)
- .NET releases and support: [learn.microsoft.com/dotnet/core/releases-and-support](https://learn.microsoft.com/dotnet/core/releases-and-support)
- FileSystemWatcher: [learn.microsoft.com/dotnet/api/system.io.filesystemwatcher?view=net-10.0](https://learn.microsoft.com/dotnet/api/system.io.filesystemwatcher?view=net-10.0)
- FileSystemWatcher.Error and buffer overflow: [learn.microsoft.com/dotnet/api/system.io.filesystemwatcher.error?view=net-10.0](https://learn.microsoft.com/dotnet/api/system.io.filesystemwatcher.error?view=net-10.0)
- SHA256.HashData: [learn.microsoft.com/dotnet/api/system.security.cryptography.sha256.hashdata?view=net-10.0](https://learn.microsoft.com/dotnet/api/system.security.cryptography.sha256.hashdata?view=net-10.0)
- dotnet publish: [learn.microsoft.com/dotnet/core/tools/dotnet-publish](https://learn.microsoft.com/dotnet/core/tools/dotnet-publish)

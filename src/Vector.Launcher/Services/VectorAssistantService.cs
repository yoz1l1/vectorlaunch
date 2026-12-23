using System.IO;
using System.Text;

namespace Vector.Launcher.Services;

public sealed class VectorAssistantService
{
    public string Answer(string question)
    {
        if (string.IsNullOrWhiteSpace(question))
            return "Напиши вопрос о настройках Vector или выбери latest.log для диагностики.";
        if (ContainsAny(question, "озу", "оператив", "ram", "памят"))
            return "Память настраивается в «Настройки» → «Максимальная оперативная память». Выбери лимит и сохрани настройки. Оставь часть памяти для Windows и других приложений.";
        if (ContainsAny(question, "ник", "nickname", "имя"))
            return "Никнейм меняется в «Настройки» → «Игровой никнейм». Это локальная подпись профиля Vector, а не авторизация Minecraft.";
        if (ContainsAny(question, "профил", "верси"))
            return "Открой «Версии Minecraft», выбери версию и нажми «Создать профиль». У каждого профиля отдельная папка с игровыми файлами.";
        if (ContainsAny(question, "сборк", "модпак", "мод"))
            return "Во вкладке «Сборки» можно создать рабочую папку, добавить моды, обновить ZIP или импортировать архив. Для публикации загрузи ZIP в свой Google Drive, включи доступ «Все, у кого есть ссылка» и добавь ссылку в каталог. Для скачивания открой карточку сборки и перейди на Google Drive автора. Сам лаунчер не проверяет содержимое ZIP на вирусы.";
        if (ContainsAny(question, "ошиб", "вылет", "краш", "не запуска"))
            return "Открой Vector AI и нажми «Разобрать лог Minecraft», затем выбери latest.log или crash-report. Анализ выполняется локально.";
        return "Я пока локальный помощник и диагност. Могу подсказать настройки RAM, никнейма, профилей и сборок. Для конкретного сбоя выбери latest.log или crash-report.";
    }

    public string Diagnose(string logText, string fileName)
    {
        if (string.IsNullOrWhiteSpace(logText))
            return "Файл пустой или не содержит читаемого текста.";

        var findings = new List<string>();
        var lower = logText.ToLowerInvariant();
        if (lower.Contains("outofmemoryerror") || lower.Contains("java heap space"))
            findings.Add("Недостаточно памяти Java. Проверь лимит RAM, закрой тяжёлые приложения и отключи ресурсоёмкие шейдеры или моды.");
        if (lower.Contains("unsupportedclassversionerror") || lower.Contains("class file version"))
            findings.Add("Вероятна несовместимая версия Java. Проверь требования Minecraft и выбранного загрузчика.");
        if (lower.Contains("mod resolution failed") || lower.Contains("depends on") || lower.Contains("incompatible mod set"))
            findings.Add("Вероятна проблема зависимостей модов. Проверь версии модов, Minecraft и загрузчика.");
        if (lower.Contains("could not create the java virtual machine") || lower.Contains("unrecognized vm option"))
            findings.Add("Java не приняла параметры запуска. Проверь JVM-аргументы и убери неизвестные параметры.");
        if (lower.Contains("glfw error") || lower.Contains("opengl") || lower.Contains("lwjgl"))
            findings.Add("Есть признаки проблемы графической подсистемы. Проверь и обнови драйвер видеокарты.");
        if (lower.Contains("no space left on device") || lower.Contains("not enough space"))
            findings.Add("Похоже, на диске не хватает места. Проверь свободное пространство.");
        if (lower.Contains("failed to download") || lower.Contains("connection timed out") || lower.Contains("unknownhostexception"))
            findings.Add("Есть признаки сетевой ошибки. Проверь соединение и настройки DNS.");
        if (lower.Contains("accessdeniedexception") || lower.Contains("access is denied"))
            findings.Add("Похоже на отказ в доступе к файлу. Проверь права пользователя и блокировку защитным ПО.");

        var important = logText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                           line.Contains("exception", StringComparison.OrdinalIgnoreCase) ||
                           line.Contains("caused by", StringComparison.OrdinalIgnoreCase) ||
                           line.Contains("failed", StringComparison.OrdinalIgnoreCase))
            .TakeLast(6).ToArray();

        var result = new StringBuilder();
        result.AppendLine($"Локальный анализ: {Path.GetFileName(fileName)}");
        result.AppendLine();
        if (findings.Count == 0)
            result.AppendLine("Не найдено знакомых шаблонов ошибок. Проверь последние строки журнала и первый блок Exception / Caused by. По одному логу нельзя надёжно определить все причины.");
        else
        {
            result.AppendLine("Возможные причины и что проверить:");
            for (var index = 0; index < findings.Count; index++)
                result.AppendLine($"{index + 1}. {findings[index]}");
        }
        if (important.Length > 0)
        {
            result.AppendLine();
            result.AppendLine("Важные строки журнала:");
            foreach (var line in important)
                result.AppendLine("• " + (line.Length > 240 ? line[..240] + "…" : line.Trim()));
        }
        result.AppendLine();
        result.Append("Анализ выполнен на этом компьютере. Содержимое файла не отправлялось на сервер.");
        return result.ToString();
    }

    private static bool ContainsAny(string value, params string[] terms) =>
        terms.Any(term => value.Contains(term, StringComparison.OrdinalIgnoreCase));
}
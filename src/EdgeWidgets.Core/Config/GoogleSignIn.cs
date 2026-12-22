namespace EdgeWidgets.Core.Config;

/// <summary>
/// A new Google widget opens through Google's sign-in page. Signed out, Calendar, Tasks and Gmail
/// would otherwise show a product page with adverts; signed in, Google goes straight on to the app.
/// </summary>
public static class GoogleSignIn
{
    // Window title words that show the app itself has loaded, in the languages Google translates
    // the name to. Gmail and Keep keep their name everywhere.
    private static readonly Dictionary<string, string[]> Apps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["calendar.google.com"] = new[] { "Calendar", "Kalender", "Kalendar", "Kalendář", "Kalendár", "Kalendarz", "Kalenteri", "Agenda", "Calendário", "Naptár", "Takvim", "Lịch", "Календар", "Ημερολόγιο", "カレンダー", "日历", "日曆", "캘린더", "ปฏิทิน", "تقويم", "יומן", "कैलेंडर", "ক্যালেন্ডার" },
        ["tasks.google.com"] = new[] { "Tasks", "Aufgaben", "Tareas", "Tâches", "Attività", "Tarefas", "Taken", "Zadania", "Uppgifter", "Opgaver", "Oppgaver", "Tehtävät", "Úkoly", "Görevler", "Задачи", "Завдання", "ToDo", "タスク", "任务", "工作", "할 일", "Tugas" },
        ["keep.google.com"] = new[] { "Keep" },
        ["mail.google.com"] = new[] { "Gmail" },
    };

    /// <summary>
    /// True for a Google app address without an account number: "/u/1/" already names an account,
    /// which the sign-in page might replace with the default one.
    /// </summary>
    public static bool AppliesTo(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && Apps.ContainsKey(u.Host) &&
        !System.Text.RegularExpressions.Regex.IsMatch(u.AbsolutePath, "/u/[0-9]+(/|$)");

    /// <summary>Google's sign-in page, going on to <paramref name="url"/>.</summary>
    public static string Address(string url) =>
        "https://accounts.google.com/ServiceLogin?continue=" + Uri.EscapeDataString(url);

    /// <summary>
    /// True once the widget shows the app rather than the sign-in page. <paramref name="pageUrl"/> is
    /// the address the extension reported; without it only the window title is known.
    /// </summary>
    public static bool HasArrived(string url, string? windowTitle, string? pageUrl)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var own) || !Apps.TryGetValue(own.Host, out var words)) return true;
        if (Uri.TryCreate(pageUrl, UriKind.Absolute, out var page))
            return string.Equals(page.Host, own.Host, StringComparison.OrdinalIgnoreCase);
        // Until a page sets its title, the window shows the address, which names the app too.
        string t = windowTitle ?? "";
        if (t.Contains("google.com/", StringComparison.OrdinalIgnoreCase) || t.Contains("://")) return false;
        return words.Any(w => t.Contains(w, StringComparison.OrdinalIgnoreCase));
    }
}

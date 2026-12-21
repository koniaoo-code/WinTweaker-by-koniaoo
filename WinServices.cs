namespace WinTweaker.Services;

public sealed record SvcItem(string Name, string Title, string Desc, bool Running);

/// <summary>Curated set of commonly-tweaked Windows services: status + on/off.</summary>
public static class WinServices
{
    // service name, friendly title, Russian description, English description
    private static readonly (string Name, string Title, string RuDesc, string EnDesc)[] Curated =
    {
        ("DiagTrack",        "Connected User Experiences", "Телеметрия и диагностика Microsoft", "Microsoft telemetry and diagnostics"),
        ("dmwappushservice", "WAP Push Message Routing",   "Маршрутизация push-сообщений",       "Routes push messages"),
        ("SysMain",          "SysMain (Superfetch)",       "Предзагрузка приложений в ОЗУ",      "Preloads apps into RAM"),
        ("WSearch",          "Windows Search",             "Индексирование поиска",              "Search indexing"),
        ("Spooler",          "Print Spooler",              "Очередь печати",                     "Print queue"),
        ("Fax",              "Fax",                        "Служба факса",                       "Fax service"),
        ("RemoteRegistry",   "Remote Registry",            "Удалённый доступ к реестру",         "Remote registry access"),
        ("MapsBroker",       "Downloaded Maps Manager",    "Офлайн-карты",                       "Offline maps"),
        ("RetailDemo",       "Retail Demo Service",        "Демо-режим магазина",                "Retail demo mode"),
        ("WMPNetworkSvc",    "WMP Network Sharing",        "Сетевой доступ Windows Media Player", "Windows Media Player network sharing"),
        ("XblGameSave",      "Xbox Live Game Save",        "Сохранения Xbox Live",               "Xbox Live saves"),
        ("PhoneSvc",         "Phone Service",              "Телефония",                          "Telephony"),
    };

    public static Task<List<SvcItem>> ScanAsync(string lang) => Task.Run(() => Scan(lang));

    private static List<SvcItem> Scan(string lang)
    {
        bool ru = lang != "en";
        string names = string.Join(",", Curated.Select(c => "'" + c.Name + "'"));
        string script =
            $"@({names}) | ForEach-Object {{ $s = Get-Service -Name $_ -ErrorAction SilentlyContinue; " +
            "if($s){ $_ + '|' + ($s.Status -eq 'Running') } }";
        string raw = CommandRunner.RunPowerShell(script, 20_000);

        var status = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in raw.Split('\n'))
        {
            var s = line.Trim();
            if (!s.Contains('|')) continue;
            var p = s.Split('|');
            status[p[0].Trim()] = p[1].Trim().Equals("True", StringComparison.OrdinalIgnoreCase);
        }

        var list = new List<SvcItem>();
        foreach (var c in Curated)
            if (status.TryGetValue(c.Name, out var running))
                list.Add(new SvcItem(c.Name, c.Title, ru ? c.RuDesc : c.EnDesc, running));
        return list;
    }

    public static Task SetAsync(string name, bool run) => Task.Run(() =>
    {
        string cmd = run
            ? $"sc config {name} start= auto & sc start {name}"
            : $"sc stop {name} & sc config {name} start= disabled";
        CommandRunner.Run(cmd);
    });
}

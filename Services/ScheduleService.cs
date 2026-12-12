using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClosedXML.Excel;
using OnlineSchedule.Models;

namespace OnlineSchedule.Services;

/// <summary>
/// Хранит события, проверяет пересечения слотов, сохраняет в Data/schedule.json,
/// умеет импортировать и экспортировать JSON, CSV и iCalendar (.ics).
/// </summary>
public class ScheduleService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly string[] DateFormats =
    {
        "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss",
        "dd.MM.yyyy HH:mm", "dd.MM.yyyy HH:mm:ss"
    };

    private readonly object _lock = new();
    private readonly List<ScheduleEvent> _events = new();
    private readonly string _path;

    public event Action? Changed;

    public ScheduleService(IWebHostEnvironment env)
    {
        var dir = Path.Combine(env.ContentRootPath, "Data");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "schedule.json");
        Load();
    }

    // ---------- Чтение ----------

    public IReadOnlyList<ScheduleEvent> GetAll()
    {
        lock (_lock)
            return _events.OrderBy(e => e.Slot.Start).Select(e => e.Clone()).ToList();
    }

    public IReadOnlyList<ScheduleEvent> GetInRange(TimeSlot range)
    {
        lock (_lock)
            return _events.Where(e => e.Slot.Overlaps(range))
                          .OrderBy(e => e.Slot.Start).Select(e => e.Clone()).ToList();
    }

    public ScheduleEvent? Get(Guid id)
    {
        lock (_lock)
            return _events.FirstOrDefault(e => e.Id == id)?.Clone();
    }

    // ---------- Изменение ----------

    public OperationResult Add(ScheduleEvent ev, bool allowOverlap = false)
    {
        lock (_lock)
        {
            var error = Validate(ev, allowOverlap);
            if (error != null) return OperationResult.Fail(error);
            if (ev.Id == Guid.Empty) ev.Id = Guid.NewGuid();
            _events.Add(ev.Clone());
            Save();
        }
        Changed?.Invoke();
        return OperationResult.Success();
    }

    public OperationResult Update(ScheduleEvent ev, bool allowOverlap = false)
    {
        lock (_lock)
        {
            var index = _events.FindIndex(e => e.Id == ev.Id);
            if (index < 0) return OperationResult.Fail("Событие не найдено.");
            var error = Validate(ev, allowOverlap);
            if (error != null) return OperationResult.Fail(error);
            _events[index] = ev.Clone();
            Save();
        }
        Changed?.Invoke();
        return OperationResult.Success();
    }

    public bool Delete(Guid id)
    {
        bool removed;
        lock (_lock)
        {
            removed = _events.RemoveAll(e => e.Id == id) > 0;
            if (removed) Save();
        }
        if (removed) Changed?.Invoke();
        return removed;
    }

    // Вызывать только под lock.
    private string? Validate(ScheduleEvent ev, bool allowOverlap)
    {
        if (string.IsNullOrWhiteSpace(ev.Title)) return "Название не может быть пустым.";
        if (!ev.Slot.IsValid) return "Время окончания должно быть позже времени начала.";
        if (!allowOverlap)
        {
            var other = _events.FirstOrDefault(e => e.Id != ev.Id && e.Slot.Overlaps(ev.Slot));
            if (other != null)
                return $"Слот пересекается с событием «{other.Title}» " +
                       $"({other.Slot.Start:dd.MM HH:mm}–{other.Slot.End:HH:mm}).";
        }
        return null;
    }

    // ---------- Хранение ----------

    private void Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var list = JsonSerializer.Deserialize<List<ScheduleEvent>>(File.ReadAllText(_path), JsonOptions);
                if (list != null) _events.AddRange(list);
                return;
            }
        }
        catch
        {
            // Повреждённый файл — начинаем с пустого расписания.
            return;
        }

        SeedDemoData();
        Save();
    }

    private void Save()
    {
        File.WriteAllText(_path, JsonSerializer.Serialize(_events, JsonOptions), Encoding.UTF8);
    }

    private void SeedDemoData()
    {
        var monday = DateTime.Today.AddDays(-(((int)DateTime.Today.DayOfWeek + 6) % 7));
        ScheduleEvent Make(string title, EventCategory cat, int day, int h1, int m1, int h2, int m2, string? place) => new()
        {
            Title = title,
            Category = cat,
            Location = place,
            Slot = new TimeSlot
            {
                Start = monday.AddDays(day).AddHours(h1).AddMinutes(m1),
                End = monday.AddDays(day).AddHours(h2).AddMinutes(m2)
            }
        };

        _events.Add(Make("Программирование", EventCategory.Lesson, 0, 9, 0, 10, 30, "Ауд. 301"));
        _events.Add(Make("Планёрка команды", EventCategory.Meeting, 1, 11, 0, 11, 45, "Онлайн"));
        _events.Add(Make("Сдать лабораторную", EventCategory.Task, 2, 14, 0, 15, 0, null));
        _events.Add(Make("Базы данных", EventCategory.Lesson, 3, 10, 40, 12, 10, "Ауд. 215"));
    }

    // ---------- Экспорт ----------

    public string ExportJson() => JsonSerializer.Serialize(GetAll(), JsonOptions);

    public string ExportCsv()
    {
        var sb = new StringBuilder("\uFEFF");
        sb.Append("Id;Title;Description;Location;Category;Start;End\r\n");
        foreach (var e in GetAll())
        {
            sb.Append(string.Join(';', new[]
            {
                e.Id.ToString(), CsvEscape(e.Title), CsvEscape(e.Description ?? ""), CsvEscape(e.Location ?? ""),
                e.Category.ToString(),
                e.Slot.Start.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                e.Slot.End.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            }));
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    public byte[] ExportXlsx()
    {
        var events = GetAll();
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Расписание");

        string[] headers = { "Название", "Категория", "Начало", "Окончание", "Место", "Описание", "Id" };
        for (int c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];

        var head = ws.Range(1, 1, 1, headers.Length);
        head.Style.Font.Bold = true;
        head.Style.Font.FontColor = XLColor.White;
        head.Style.Fill.BackgroundColor = XLColor.FromHtml("#3B6DF0");
        head.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(1).Height = 24;

        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            int r = i + 2;
            ws.Cell(r, 1).Value = e.Title;
            ws.Cell(r, 2).Value = e.Category.ToDisplay();
            ws.Cell(r, 3).Value = e.Slot.Start;
            ws.Cell(r, 4).Value = e.Slot.End;
            ws.Cell(r, 5).Value = e.Location ?? "";
            ws.Cell(r, 6).Value = e.Description ?? "";
            ws.Cell(r, 7).Value = e.Id.ToString();

            var color = e.Category switch
            {
                EventCategory.Lesson => "#DCE6FF",
                EventCategory.Meeting => "#EBDFFF",
                EventCategory.Task => "#FFF0CC",
                _ => "#ECEEF1"
            };
            ws.Range(r, 1, r, headers.Length).Style.Fill.BackgroundColor = XLColor.FromHtml(color);
        }

        if (events.Count > 0)
            ws.Range(2, 3, events.Count + 1, 4).Style.DateFormat.Format = "dd.MM.yyyy HH:mm";

        var all = ws.Range(1, 1, events.Count + 1, headers.Length);
        all.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        all.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        all.Style.Border.OutsideBorderColor = XLColor.FromHtml("#C9CED9");
        all.Style.Border.InsideBorderColor = XLColor.FromHtml("#C9CED9");
        all.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        all.SetAutoFilter();

        double[] widths = { 30, 14, 18, 18, 20, 45, 38 };
        for (int c = 0; c < widths.Length; c++) ws.Column(c + 1).Width = widths[c];
        ws.Column(6).Style.Alignment.WrapText = true;
        ws.Column(7).Style.Font.FontColor = XLColor.Gray;
        ws.SheetView.FreezeRows(1);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public string ExportIcs()
    {
        var sb = new StringBuilder();
        void Line(string s)
        {
            // Складывание строк по RFC 5545 (с запасом по длине).
            const int max = 60;
            for (int i = 0; i < s.Length; i += max)
            {
                sb.Append(i == 0 ? "" : " ");
                sb.Append(s, i, Math.Min(max, s.Length - i));
                sb.Append("\r\n");
            }
        }

        Line("BEGIN:VCALENDAR");
        Line("VERSION:2.0");
        Line("PRODID:-//OnlineSchedule//RU");
        Line("CALSCALE:GREGORIAN");
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        foreach (var e in GetAll())
        {
            Line("BEGIN:VEVENT");
            Line($"UID:{e.Id}@onlineschedule");
            Line($"DTSTAMP:{stamp}");
            Line($"DTSTART:{e.Slot.Start.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture)}");
            Line($"DTEND:{e.Slot.End.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture)}");
            Line($"SUMMARY:{IcsEscape(e.Title)}");
            if (!string.IsNullOrWhiteSpace(e.Description)) Line($"DESCRIPTION:{IcsEscape(e.Description)}");
            if (!string.IsNullOrWhiteSpace(e.Location)) Line($"LOCATION:{IcsEscape(e.Location)}");
            Line($"CATEGORIES:{e.Category}");
            Line("END:VEVENT");
        }
        Line("END:VCALENDAR");
        return sb.ToString();
    }

    // ---------- Импорт ----------

    public ImportResult ImportJson(string text, bool replace, bool allowOverlap)
    {
        try
        {
            var list = JsonSerializer.Deserialize<List<ScheduleEvent>>(text, JsonOptions);
            if (list == null) return ImportResult.Fail("Файл JSON пуст.");
            foreach (var e in list)
            {
                if (e.Id == Guid.Empty) e.Id = Guid.NewGuid();
                e.Slot ??= new TimeSlot();
            }
            return ImportEvents(list, replace, allowOverlap);
        }
        catch (JsonException ex)
        {
            return ImportResult.Fail("Некорректный JSON: " + ex.Message);
        }
    }

    public ImportResult ImportCsv(string text, bool replace, bool allowOverlap)
    {
        text = text.TrimStart('\uFEFF');
        var firstLine = text.Split('\n', 2)[0];
        var delimiter = firstLine.Contains(';') && !firstLine.Contains(',') ? ';' : ',';
        var rows = ParseCsv(text, delimiter);
        if (rows.Count == 0) return ImportResult.Fail("Файл CSV пуст.");

        var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Col(string name) => header.IndexOf(name);
        int iTitle = Col("title"), iStart = Col("start"), iEnd = Col("end");
        if (iTitle < 0 || iStart < 0 || iEnd < 0)
            return ImportResult.Fail("В заголовке CSV должны быть колонки Title, Start, End.");
        int iId = Col("id"), iDesc = Col("description"), iLoc = Col("location"), iCat = Col("category");

        string Get(List<string> r, int i) => i >= 0 && i < r.Count ? r[i].Trim() : "";

        var events = new List<ScheduleEvent>();
        var skipped = new List<string>();
        for (int n = 1; n < rows.Count; n++)
        {
            var r = rows[n];
            if (!TryParseDate(Get(r, iStart), out var start) || !TryParseDate(Get(r, iEnd), out var end))
            {
                skipped.Add($"Строка {n + 1}: не удалось разобрать дату.");
                continue;
            }
            var ev = new ScheduleEvent
            {
                Id = Guid.TryParse(Get(r, iId), out var id) ? id : Guid.NewGuid(),
                Title = Get(r, iTitle),
                Description = NullIfEmpty(Get(r, iDesc)),
                Location = NullIfEmpty(Get(r, iLoc)),
                Category = Enum.TryParse<EventCategory>(Get(r, iCat), true, out var cat) ? cat : EventCategory.Other,
                Slot = new TimeSlot { Start = start, End = end }
            };
            events.Add(ev);
        }

        var result = ImportEvents(events, replace, allowOverlap);
        result.Skipped += skipped.Count;
        result.Messages.InsertRange(0, skipped);
        return result;
    }

    public ImportResult ImportIcs(string text, bool replace, bool allowOverlap)
    {
        var lines = UnfoldIcs(text);
        if (!lines.Any(l => l.Trim().Equals("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase)))
            return ImportResult.Fail("Это не файл iCalendar (.ics).");

        var events = new List<ScheduleEvent>();
        bool inEvent = false, allDay = false;
        string title = "", desc = "", loc = "", cats = "", uid = "";
        DateTime? start = null, end = null;

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                inEvent = true; allDay = false;
                title = desc = loc = cats = uid = "";
                start = end = null;
                continue;
            }
            if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                inEvent = false;
                if (start == null) continue;
                var s = start.Value;
                var e = end ?? (allDay ? s.AddDays(1) : s.AddHours(1));
                var idPart = uid.Split('@')[0];
                events.Add(new ScheduleEvent
                {
                    Id = Guid.TryParse(idPart, out var id) ? id : Guid.NewGuid(),
                    Title = title,
                    Description = NullIfEmpty(desc),
                    Location = NullIfEmpty(loc),
                    Category = Enum.TryParse<EventCategory>(cats.Split(',')[0], true, out var c) ? c : EventCategory.Other,
                    Slot = new TimeSlot { Start = s, End = e }
                });
                continue;
            }
            if (!inEvent) continue;

            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var nameWithParams = line[..colon];
            var value = line[(colon + 1)..];
            var name = nameWithParams.Split(';')[0].ToUpperInvariant();

            switch (name)
            {
                case "UID": uid = value; break;
                case "SUMMARY": title = IcsUnescape(value); break;
                case "DESCRIPTION": desc = IcsUnescape(value); break;
                case "LOCATION": loc = IcsUnescape(value); break;
                case "CATEGORIES": cats = IcsUnescape(value); break;
                case "DTSTART":
                    start = ParseIcsDate(value, out allDay);
                    break;
                case "DTEND":
                    end = ParseIcsDate(value, out _);
                    break;
            }
        }

        return ImportEvents(events, replace, allowOverlap);
    }

    public ImportResult ImportXlsx(Stream stream, bool replace, bool allowOverlap)
    {
        try
        {
            using var wb = new XLWorkbook(stream);
            var ws = wb.Worksheets.First();
            var used = ws.RangeUsed();
            if (used == null) return ImportResult.Fail("Файл Excel пуст.");

            int firstRow = used.FirstRow().RowNumber();
            int lastRow = used.LastRow().RowNumber();

            var map = new Dictionary<string, int>();
            foreach (var cell in ws.Row(firstRow).CellsUsed())
                map[cell.GetString().Trim().ToLowerInvariant()] = cell.Address.ColumnNumber;

            int Col(params string[] names) =>
                names.Select(n => map.TryGetValue(n, out var c) ? c : 0).FirstOrDefault(c => c > 0);

            int iTitle = Col("название", "title"), iStart = Col("начало", "start"), iEnd = Col("окончание", "end");
            if (iTitle == 0 || iStart == 0 || iEnd == 0)
                return ImportResult.Fail("В первой строке должны быть колонки «Название», «Начало», «Окончание».");
            int iCat = Col("категория", "category"), iLoc = Col("место", "location"),
                iDesc = Col("описание", "description"), iId = Col("id");

            string Get(int row, int col) => col > 0 ? ws.Cell(row, col).GetString().Trim() : "";

            var events = new List<ScheduleEvent>();
            var skipped = new List<string>();
            for (int r = firstRow + 1; r <= lastRow; r++)
            {
                if (string.IsNullOrWhiteSpace(Get(r, iTitle)) && ws.Cell(r, iStart).IsEmpty()) continue;
                if (!TryCellDate(ws.Cell(r, iStart), out var start) || !TryCellDate(ws.Cell(r, iEnd), out var end))
                {
                    skipped.Add($"Строка {r}: не удалось разобрать дату.");
                    continue;
                }
                var catText = Get(r, iCat);
                var category = Enum.GetValues<EventCategory>()
                    .Cast<EventCategory?>()
                    .FirstOrDefault(c => c!.Value.ToDisplay().Equals(catText, StringComparison.OrdinalIgnoreCase))
                    ?? (Enum.TryParse<EventCategory>(catText, true, out var parsed) ? parsed : EventCategory.Other);

                events.Add(new ScheduleEvent
                {
                    Id = Guid.TryParse(Get(r, iId), out var id) ? id : Guid.NewGuid(),
                    Title = Get(r, iTitle),
                    Description = NullIfEmpty(Get(r, iDesc)),
                    Location = NullIfEmpty(Get(r, iLoc)),
                    Category = category,
                    Slot = new TimeSlot { Start = start, End = end }
                });
            }

            var result = ImportEvents(events, replace, allowOverlap);
            result.Skipped += skipped.Count;
            result.Messages.InsertRange(0, skipped);
            return result;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return ImportResult.Fail("Не удалось прочитать файл Excel: " + ex.Message);
        }
    }

    private static bool TryCellDate(IXLCell cell, out DateTime value)
    {
        if (cell.DataType == XLDataType.DateTime)
        {
            value = cell.GetDateTime();
            return true;
        }
        return TryParseDate(cell.GetString().Trim(), out value);
    }

    private ImportResult ImportEvents(IEnumerable<ScheduleEvent> candidates, bool replace, bool allowOverlap)
    {
        var result = new ImportResult();
        lock (_lock)
        {
            if (replace) _events.Clear();
            foreach (var ev in candidates)
            {
                if (_events.Any(e => e.Id == ev.Id))
                {
                    result.Skipped++;
                    result.Messages.Add($"«{ev.Title}»: уже есть в расписании.");
                    continue;
                }
                var error = Validate(ev, allowOverlap);
                if (error != null)
                {
                    result.Skipped++;
                    result.Messages.Add($"«{ev.Title}»: {error}");
                    continue;
                }
                _events.Add(ev.Clone());
                result.Added++;
            }
            Save();
        }
        Changed?.Invoke();
        return result;
    }

    // ---------- Вспомогательные функции ----------

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static bool TryParseDate(string s, out DateTime value) =>
        DateTime.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out value)
        || DateTime.TryParse(s, new CultureInfo("ru-RU"), DateTimeStyles.None, out value);

    private static string CsvEscape(string s) =>
        s.IndexOfAny(new[] { ',', ';', '"', '\r', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    private static List<List<string>> ParseCsv(string text, char delimiter)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false;

        void EndRow()
        {
            row.Add(sb.ToString());
            sb.Clear();
            if (!(row.Count == 1 && row[0].Length == 0)) rows.Add(row);
            row = new List<string>();
        }

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                    else quoted = false;
                }
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == delimiter) { row.Add(sb.ToString()); sb.Clear(); }
            else if (c == '\r') { }
            else if (c == '\n') EndRow();
            else sb.Append(c);
        }
        if (sb.Length > 0 || row.Count > 0) EndRow();
        return rows;
    }

    private static string IcsEscape(string s) =>
        s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,")
         .Replace("\r\n", "\\n").Replace("\n", "\\n");

    private static string IcsUnescape(string s)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                i++;
                sb.Append(s[i] is 'n' or 'N' ? '\n' : s[i]);
            }
            else sb.Append(s[i]);
        }
        return sb.ToString();
    }

    private static List<string> UnfoldIcs(string text)
    {
        var result = new List<string>();
        foreach (var line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if ((line.StartsWith(' ') || line.StartsWith('\t')) && result.Count > 0)
                result[^1] += line[1..];
            else
                result.Add(line);
        }
        return result;
    }

    private static DateTime? ParseIcsDate(string value, out bool allDay)
    {
        value = value.Trim();
        allDay = false;
        if (DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        {
            allDay = true;
            return d;
        }
        if (value.EndsWith('Z') &&
            DateTime.TryParseExact(value, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc))
            return utc.ToLocalTime();
        if (DateTime.TryParseExact(value, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            return local;
        return null;
    }
}

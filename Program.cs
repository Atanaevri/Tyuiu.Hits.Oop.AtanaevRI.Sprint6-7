using System.Text;
using OnlineSchedule.Components;
using OnlineSchedule.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddSingleton<ScheduleService>();

var app = builder.Build();

app.UseStaticFiles();
app.UseAntiforgery();

// Экспорт расписания: /export/xlsx, /export/json, /export/csv, /export/ics
app.MapGet("/export/{format}", (string format, ScheduleService schedule) =>
    format.ToLowerInvariant() switch
    {
        "xlsx" => Results.File(schedule.ExportXlsx(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "schedule.xlsx"),
        "json" => Results.File(Encoding.UTF8.GetBytes(schedule.ExportJson()), "application/json", "schedule.json"),
        "csv" => Results.File(Encoding.UTF8.GetBytes(schedule.ExportCsv()), "text/csv", "schedule.csv"),
        "ics" => Results.File(Encoding.UTF8.GetBytes(schedule.ExportIcs()), "text/calendar", "schedule.ics"),
        _ => Results.NotFound()
    });

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();

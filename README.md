# Онлайн-расписание (Blazor)

Приложение для планирования и просмотра расписания на ASP.NET Core Blazor (Interactive Server).

## Запуск

Проект на .NET 9 (Visual Studio 2022). Для .NET 8 или 10 поменяйте `TargetFramework` в `OnlineSchedule.csproj`.

```bash
dotnet run
```

Откройте адрес из консоли (обычно http://localhost:5000). При первом запуске создаётся
`Data/schedule.json` с демо-событиями; все изменения сохраняются в этот файл.

## Соответствие ТЗ

| Требование | Где реализовано |
|---|---|
| Классы для событий и временных слотов | `Models/ScheduleEvent.cs`, `Models/TimeSlot.cs` (проверка пересечений `Overlaps`) |
| Интерфейс создания и редактирования событий | `Components/Pages/EventEditor.razor` (создание, правка, удаление, валидация) |
| Импорт и экспорт расписаний | `Components/Pages/Transfer.razor`, `Services/ScheduleService.cs` — Excel (.xlsx), JSON, CSV, iCalendar (.ics) |
| Blazor как веб-интерфейс и интерактивное управление | `Components/Pages/Schedule.razor` — недельный вид, навигация по неделям, поиск, фильтр по категории |

## Структура

```
Models/      TimeSlot, ScheduleEvent, EventCategory
Services/    ScheduleService (CRUD, пересечения, хранение, импорт/экспорт)
Components/  App, Routes, Layout, Pages (Schedule, EventEditor, Transfer)
wwwroot/     app.css
Program.cs   конфигурация и эндпоинты /export/{json|csv|ics}
```

## Формат CSV

```
Id;Title;Description;Location;Category;Start;End
```
Обязательны `Title`, `Start`, `End` (форматы дат: `2026-12-08 09:00` или `08.12.2026 09:00`).
Разделитель `;` (при импорте допускается и `,`). Категории: Lesson, Meeting, Task, Other.

using Microsoft.EntityFrameworkCore;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;
using TutorBot.Data;
using TutorBot.Helpers;
using TutorBot.Models;

namespace TutorBot.Services;

public class AdminService
{
    private readonly ITelegramBotClient _bot;
    private readonly UiService _ui;
    private readonly CalendarService _calendar;
    private readonly SessionStore _store;
    private readonly string _connectionString;
    private readonly long _adminId;

    public AdminService(ITelegramBotClient bot, UiService ui, CalendarService calendar, SessionStore store, string connectionString, long adminId)
    {
        _bot = bot;
        _ui = ui;
        _calendar = calendar;
        _store = store;
        _connectionString = connectionString;
        _adminId = adminId;
    }

    // ================= ЗАЯВКИ =================

    public async Task ShowApplicationsAsync(long chatId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var apps = await db.Applications.OrderByDescending(a => a.Id).Take(20).ToListAsync(ct);

        if (apps.Count == 0)
        {
            var emptyKb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") }
            });
            await _ui.SendScreenAsync(chatId, "🆕 Заявок пока нет.", emptyKb, ct);
            return;
        }

        var buttons = apps.Select(a => new[]
        {
            InlineKeyboardButton.WithCallbackData(
                $"📄 №{a.Id} {a.Name} ({a.Grade} кл) {BotHelpers.FormatDateRu(a.RequestedDateTime)} {BotHelpers.FormatTime(a.RequestedDateTime)} — {BotHelpers.TranslateStatus(a.Status)}",
                $"app_view_{a.Id}")
        }).ToList();

        buttons.Add(new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") });

        await _ui.SendScreenAsync(chatId, "🆕 Последние заявки:", new InlineKeyboardMarkup(buttons), ct);
    }

    public async Task ShowApplicationCardAsync(long chatId, int id, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var app = await db.Applications.FindAsync(new object[] { id }, ct);
        if (app == null)
        {
            await _ui.SendScreenAsync(chatId, "⚠️ Заявка не найдена.", null, ct);
            return;
        }

        var typeLabel = app.IsTrial ? "Пробный урок" : "Следующий урок";
        var text =
            $"📄 Заявка №{app.Id} ({typeLabel})\n\n" +
            $"👤 Имя: {app.Name}\n" +
            $"🎓 Класс: {app.Grade}\n" +
            $"📚 Предмет: {app.Subject}\n" +
            $"💰 Стоимость: {app.Price} ₽{(app.IsTrial ? " (пробный — бесплатно)" : "")}\n" +
            $"📊 Уровень: {app.Level}\n" +
            $"📝 О себе: {app.Bio}\n" +
            $"🕒 Время: {BotHelpers.FormatDateRu(app.RequestedDateTime)} в {BotHelpers.FormatTime(app.RequestedDateTime)} ({BotHelpers.GetWeekdayRu(app.RequestedDateTime.DayOfWeek)})\n" +
            $"🆔 TG ID: {app.TgId}\n" +
            $"📌 Статус: {BotHelpers.TranslateStatus(app.Status)}";

        var rows = new List<InlineKeyboardButton[]>();
        if (app.Status == "Pending")
        {
            rows.Add(new[]
            {
                InlineKeyboardButton.WithCallbackData("✅ Подтвердить", $"app_approve_{app.Id}"),
                InlineKeyboardButton.WithCallbackData("❌ Отклонить", $"app_reject_{app.Id}")
            });
        }
        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("⬅️ К заявкам", "admin_apps") });
        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") });

        await _ui.SendScreenAsync(chatId, text, new InlineKeyboardMarkup(rows), ct);
    }

    public async Task ApproveApplicationAsync(long chatId, int appId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var app = await db.Applications.FindAsync(new object[] { appId }, ct);
        if (app == null || app.Status != "Pending")
        {
            await _ui.SendScreenAsync(chatId, "⚠️ Заявка не найдена или уже обработана.", null, ct);
            return;
        }

        if (BotHelpers.HasConflict(db, app.RequestedDateTime, excludeAppId: app.Id))
        {
            var kbConflict = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ К заявке", $"app_view_{app.Id}") },
                new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") }
            });
            await _ui.SendScreenAsync(chatId, "❌ На это время уже есть другой урок или заявка! Отклони заявку или предложи другое время.", kbConflict, ct);
            return;
        }

        var st = await db.Students.FirstOrDefaultAsync(x => x.TgId == app.TgId, ct);
        if (st == null)
        {
            st = new Student
            {
                TgId = app.TgId,
                Name = app.Name,
                Grade = app.Grade,
                Subject = app.Subject,
                Price = app.Price,
                Level = app.Level,
                Bio = app.Bio,
                TrialUsed = app.IsTrial,
                TrialConducted = false,
                Status = "Active",
                CreatedAt = DateTime.Now
            };
            db.Students.Add(st);
        }
        else
        {
            st.Name = app.Name;
            st.Grade = app.Grade;
            st.Subject = app.Subject;
            st.Price = app.Price;
            st.Level = app.Level;
            st.Bio = app.Bio;
            if (app.IsTrial) st.TrialUsed = true;
        }

        await db.SaveChangesAsync(ct);

        var lesson = new Lesson
        {
            StudentId = st.Id,
            TgId = st.TgId,
            StudentName = st.Name,
            DateTime = app.RequestedDateTime,
            Subject = app.Subject,
            Price = app.Price,
            IsTrial = app.IsTrial,
            Status = "Scheduled",
            ReminderSent = false,
            StartNotified = false,
            EndNotified = false,
            CreatedAt = DateTime.Now
        };
        db.Lessons.Add(lesson);
        app.Status = "Approved";
        await db.SaveChangesAsync(ct);

        var typeLabel = app.IsTrial ? "пробный" : "следующий";
        var confirmText = BotHelpers.GetBookingConfirmText(typeLabel, app.RequestedDateTime);

        await _ui.SendPushAsync(app.TgId, confirmText, null, ct);

        var kb = new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData("⬅️ К заявкам", "admin_apps") },
            new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") }
        });
        await _ui.SendScreenAsync(chatId,
            $"✅ Заявка №{app.Id} ({app.Name}) подтверждена. Урок создан на {BotHelpers.FormatDateRu(app.RequestedDateTime)} в {BotHelpers.FormatTime(app.RequestedDateTime)}.",
            kb, ct);
    }

    public async Task RejectApplicationAsync(long chatId, int appId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var app = await db.Applications.FindAsync(new object[] { appId }, ct);
        if (app == null || app.Status != "Pending")
        {
            await _ui.SendScreenAsync(chatId, "⚠️ Заявка не найдена или уже обработана.", null, ct);
            return;
        }

        app.Status = "Rejected";
        await db.SaveChangesAsync(ct);

        await _ui.SendPushAsync(app.TgId,
            "😔 К сожалению, заявка отклонена. Вы можете выбрать другое время или написать преподавателю: @mantaaio3",
            null, ct);

        var kb = new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData("⬅️ К заявкам", "admin_apps") },
            new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") }
        });
        await _ui.SendScreenAsync(chatId, $"❌ Заявка №{app.Id} ({app.Name}) отклонена.", kb, ct);
    }

    // ================= РАСПИСАНИЕ =================

    public async Task ShowScheduleMenuAsync(long chatId, CancellationToken ct)
    {
        var kb = new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData("🕒 Мои окна (шаблоны)", "sched_templates") },
            new[] { InlineKeyboardButton.WithCallbackData("📚 Занятия учеников", "sched_lessons") },
            new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") }
        });
        await _ui.SendScreenAsync(chatId, "📅 Расписание — выбери раздел:", kb, ct);
    }

    public async Task ShowTemplatesAsync(long chatId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var templates = await db.ScheduleTemplates.OrderBy(t => t.DayOfWeek).ThenBy(t => t.TimeOfDay).ToListAsync(ct);

        var rows = new List<InlineKeyboardButton[]>();
        foreach (var t in templates)
        {
            rows.Add(new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"🗑 {BotHelpers.GetWeekdayRu(t.DayOfWeek)} — {t.TimeOfDay:hh\\:mm} (удалить)",
                    $"tpl_del_{t.Id}")
            });
        }

        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("➕ Добавить окно", "tpl_add") });
        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("⬅️ К расписанию", "admin_schedule") });
        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") });

        var text = templates.Count == 0
            ? "🕒 Шаблоны окон пусты. Добавь своё первое окно (день недели + время):"
            : "🕒 Твои повторяющиеся окна (нажми, чтобы удалить):";

        await _ui.SendScreenAsync(chatId, text, new InlineKeyboardMarkup(rows), ct);
    }

    public async Task ShowTemplateAddDaysAsync(long chatId, CancellationToken ct)
    {
        var kb = new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData("Понедельник", "tpl_day_Monday"), InlineKeyboardButton.WithCallbackData("Вторник", "tpl_day_Tuesday"), InlineKeyboardButton.WithCallbackData("Среда", "tpl_day_Wednesday") },
            new[] { InlineKeyboardButton.WithCallbackData("Четверг", "tpl_day_Thursday"), InlineKeyboardButton.WithCallbackData("Пятница", "tpl_day_Friday") },
            new[] { InlineKeyboardButton.WithCallbackData("Суббота", "tpl_day_Saturday"), InlineKeyboardButton.WithCallbackData("Воскресенье", "tpl_day_Sunday") },
            new[] { InlineKeyboardButton.WithCallbackData("⬅️ Назад", "sched_templates") }
        });
        await _ui.SendScreenAsync(chatId, "Выбери день недели для окна:", kb, ct);
    }

    public async Task DeleteTemplateAsync(long chatId, int id, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var tpl = await db.ScheduleTemplates.FindAsync(new object[] { id }, ct);
        if (tpl != null)
        {
            db.ScheduleTemplates.Remove(tpl);
            await db.SaveChangesAsync(ct);
        }
        await ShowTemplatesAsync(chatId, ct);
    }

    public async Task ShowAllLessonsAsync(long chatId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var lessons = await db.Lessons
            .Where(l => l.Status == "Scheduled")
            .OrderBy(l => l.DateTime)
            .Take(30)
            .ToListAsync(ct);

        var rows = new List<InlineKeyboardButton[]>();
        foreach (var l in lessons)
        {
            rows.Add(new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"📚 {l.StudentName} — {BotHelpers.FormatDateRu(l.DateTime)} {BotHelpers.FormatTime(l.DateTime)} ({l.Subject})",
                    $"lesson_view_{l.Id}")
            });
        }

        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("⬅️ К расписанию", "admin_schedule") });
        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") });

        var text = lessons.Count == 0
            ? "📚 Запланированных занятий пока нет."
            : "📚 Запланированные занятия (нажми для управления):";

        await _ui.SendScreenAsync(chatId, text, new InlineKeyboardMarkup(rows), ct);
    }

    public async Task ShowLessonCardAsync(long chatId, int lessonId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var l = await db.Lessons.FindAsync(new object[] { lessonId }, ct);
        if (l == null)
        {
            await _ui.SendScreenAsync(chatId, "⚠️ Урок не найден.", null, ct);
            return;
        }

        var text =
            $"📚 Урок №{l.Id}\n\n" +
            $"👤 Ученик: {l.StudentName}\n" +
            $"📚 Предмет: {l.Subject}\n" +
            $"💰 Стоимость: {l.Price} ₽\n" +
            $"🕒 Время: {BotHelpers.FormatDateRu(l.DateTime)} в {BotHelpers.FormatTime(l.DateTime)} ({BotHelpers.GetWeekdayRu(l.DateTime.DayOfWeek)})\n" +
            $"📌 Статус: {BotHelpers.TranslateLessonStatus(l.Status)}{(l.IsTrial ? " (Пробный)" : "")}";

        var rows = new List<InlineKeyboardButton[]>();
        if (l.Status == "Scheduled")
        {
            rows.Add(new[]
            {
                InlineKeyboardButton.WithCallbackData("🕒 Изменить время", $"lesson_edit_time_{l.Id}"),
                InlineKeyboardButton.WithCallbackData("✅ Урок проведён", $"lesson_complete_{l.Id}")
            });
            rows.Add(new[] { InlineKeyboardButton.WithCallbackData("❌ Отменить урок", $"lesson_cancel_{l.Id}") });
        }
        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("⬅️ К занятиям", "sched_lessons") });
        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") });

        await _ui.SendScreenAsync(chatId, text, new InlineKeyboardMarkup(rows), ct);
    }

    public async Task CompleteLessonAsync(long chatId, int lessonId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var lesson = await db.Lessons.FindAsync(new object[] { lessonId }, ct);
        if (lesson == null || lesson.Status != "Scheduled")
        {
            await _ui.SendScreenAsync(chatId, "⚠️ Урок не найден или уже не активен.", null, ct);
            return;
        }

        lesson.Status = "Completed";
        if (lesson.IsTrial && lesson.TgId != 0)
        {
            var st = await db.Students.FirstOrDefaultAsync(x => x.TgId == lesson.TgId, ct);
            if (st != null) st.TrialConducted = true;
        }
        await db.SaveChangesAsync(ct);

        if (lesson.TgId != 0)
        {
            await _ui.SendPushAsync(lesson.TgId,
                "✅ Преподаватель отметил урок как проведённый! Теперь в меню доступна запись на следующий урок.",
                null, ct);
        }

        var kb = new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData("⬅️ К занятиям", "sched_lessons") },
            new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") }
        });
        await _ui.SendScreenAsync(chatId, $"✅ Урок ученика {lesson.StudentName} отмечен как проведённый.", kb, ct);
    }

    public async Task CancelLessonAsync(long chatId, int lessonId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var lesson = await db.Lessons.FindAsync(new object[] { lessonId }, ct);
        if (lesson == null || lesson.Status != "Scheduled")
        {
            await _ui.SendScreenAsync(chatId, "⚠️ Урок не найден или уже не активен.", null, ct);
            return;
        }

        lesson.Status = "Cancelled";
        if (lesson.IsTrial && lesson.TgId != 0)
        {
            var st = await db.Students.FirstOrDefaultAsync(x => x.TgId == lesson.TgId, ct);
            if (st != null)
            {
                st.TrialUsed = false;
                st.TrialConducted = false;
            }
        }
        await db.SaveChangesAsync(ct);

        if (lesson.TgId != 0)
        {
            await _ui.SendPushAsync(lesson.TgId,
                $"❌ Преподаватель отменил урок на {BotHelpers.FormatDateRu(lesson.DateTime)} в {BotHelpers.FormatTime(lesson.DateTime)}.",
                null, ct);
        }

        await ShowAllLessonsAsync(chatId, ct);
    }

    // ================= УЧЕНИКИ =================

    public async Task ShowStudentsAsync(long chatId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var students = await db.Students
            .Where(s => s.Status == "Active")
            .OrderBy(s => s.Name)
            .ToListAsync(ct);

        var buttons = students.Select(s => new[]
        {
            InlineKeyboardButton.WithCallbackData(
                $"👤 {s.Name} — {s.Grade} кл, {s.Subject}, {s.Price} ₽{(s.TgId == 0 ? " (без TG)" : "")}",
                $"student_view_{s.Id}")
        }).ToList();

        buttons.Add(new[] { InlineKeyboardButton.WithCallbackData("➕ Добавить ученика", "student_add") });
        buttons.Add(new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") });

        var text = students.Count == 0
            ? "👥 Активных учеников пока нет. Можешь добавить вручную:"
            : "👥 Активные ученики (нажми для карточки):";

        await _ui.SendScreenAsync(chatId, text, new InlineKeyboardMarkup(buttons), ct);
    }

    public async Task ShowStudentCardAsync(long chatId, int studentId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var s = await db.Students.FindAsync(new object[] { studentId }, ct);
        if (s == null)
        {
            await _ui.SendScreenAsync(chatId, "⚠️ Ученик не найден.", null, ct);
            return;
        }

        var text =
            $"👤 Карточка ученика\n\n" +
            $"Имя: {s.Name}\n" +
            $"Класс: {s.Grade}\n" +
            $"Предмет: {s.Subject}\n" +
            $"Стоимость: {s.Price} ₽\n" +
            $"Уровень: {s.Level}\n" +
            $"О себе: {s.Bio}\n" +
            $"Пробный: {(s.TrialUsed ? "использован" : "не использован")}, проведён: {(s.TrialConducted ? "да" : "нет")}\n" +
            $"TG ID: {(s.TgId == 0 ? "не привязан" : s.TgId.ToString())}";

        var kb = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData("✏️ Изменить данные", $"student_edit_menu_{s.Id}"),
                InlineKeyboardButton.WithCallbackData("📅 Занятия", $"student_lessons_{s.Id}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData("➕ Записать на урок", $"student_book_{s.Id}"),
                InlineKeyboardButton.WithCallbackData("🔗 Привязать Telegram", $"student_bind_{s.Id}")
            },
            new[] { InlineKeyboardButton.WithCallbackData("🗑 Удалить навсегда", $"student_del_confirm_{s.Id}") },
            new[]
            {
                InlineKeyboardButton.WithCallbackData("⬅️ К ученикам", "admin_students"),
                InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu")
            }
        });

        await _ui.SendScreenAsync(chatId, text, kb, ct);
    }

    public async Task ShowStudentEditMenuAsync(long chatId, int studentId, CancellationToken ct)
    {
        var kb = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData("Имя", $"student_edit_{studentId}_name"),
                InlineKeyboardButton.WithCallbackData("Класс", $"student_edit_{studentId}_grade"),
                InlineKeyboardButton.WithCallbackData("Предмет", $"student_edit_{studentId}_subject")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData("Цена", $"student_edit_{studentId}_price"),
                InlineKeyboardButton.WithCallbackData("Уровень", $"student_edit_{studentId}_level"),
                InlineKeyboardButton.WithCallbackData("О себе", $"student_edit_{studentId}_bio")
            },
            new[] { InlineKeyboardButton.WithCallbackData("⬅️ Назад", $"student_view_{studentId}") }
        });
        await _ui.SendScreenAsync(chatId, "✏️ Что хочешь изменить?", kb, ct);
    }

    public async Task HandleStudentEditFieldAsync(long chatId, long adminId, int studentId, string field, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var s = await db.Students.FindAsync(new object[] { studentId }, ct);
        if (s == null) return;

        switch (field)
        {
            case "name":
                _store.AdminTemps[adminId] = new AdminTemp { State = AdminState.EditStudentName, StudentId = studentId };
                await _ui.SendScreenAsync(chatId, "Введи новое имя (только буквы):",
                    new InlineKeyboardMarkup(new[] { new[] { InlineKeyboardButton.WithCallbackData("❌ Отмена", $"student_view_{studentId}") } }), ct);
                break;
            case "grade":
                var kb = new InlineKeyboardMarkup(new[]
                {
                    new[] { InlineKeyboardButton.WithCallbackData("1", $"edit_sgrade_{studentId}_1"), InlineKeyboardButton.WithCallbackData("2", $"edit_sgrade_{studentId}_2"), InlineKeyboardButton.WithCallbackData("3", $"edit_sgrade_{studentId}_3") },
                    new[] { InlineKeyboardButton.WithCallbackData("4", $"edit_sgrade_{studentId}_4"), InlineKeyboardButton.WithCallbackData("5", $"edit_sgrade_{studentId}_5"), InlineKeyboardButton.WithCallbackData("6", $"edit_sgrade_{studentId}_6") },
                    new[] { InlineKeyboardButton.WithCallbackData("7", $"edit_sgrade_{studentId}_7"), InlineKeyboardButton.WithCallbackData("8", $"edit_sgrade_{studentId}_8"), InlineKeyboardButton.WithCallbackData("9", $"edit_sgrade_{studentId}_9") },
                    new[] { InlineKeyboardButton.WithCallbackData("⬅️ Назад", $"student_edit_menu_{studentId}") }
                });
                await _ui.SendScreenAsync(chatId, "Выбери новый класс:", kb, ct);
                break;
            case "subject":
                int.TryParse(s.Grade, out var g);
                if (g <= 6)
                {
                    await _ui.SendScreenAsync(chatId, "Для 1–6 классов предмет всегда «Математика».",
                        new InlineKeyboardMarkup(new[] { new[] { InlineKeyboardButton.WithCallbackData("⬅️ Назад", $"student_view_{studentId}") } }), ct);
                    return;
                }

                InlineKeyboardMarkup subjKb = g == 9
                    ? new(new[]
                    {
                        new[] { InlineKeyboardButton.WithCallbackData("Алгебра", $"edit_ssubj_{studentId}_Алгебра"), InlineKeyboardButton.WithCallbackData("Геометрия", $"edit_ssubj_{studentId}_Геометрия") },
                        new[] { InlineKeyboardButton.WithCallbackData("Подготовка к ОГЭ", $"edit_ssubj_{studentId}_Подготовка к ОГЭ") },
                        new[] { InlineKeyboardButton.WithCallbackData("⬅️ Назад", $"student_edit_menu_{studentId}") }
                    })
                    : new(new[]
                    {
                        new[] { InlineKeyboardButton.WithCallbackData("Алгебра", $"edit_ssubj_{studentId}_Алгебра"), InlineKeyboardButton.WithCallbackData("Геометрия", $"edit_ssubj_{studentId}_Геометрия") },
                        new[] { InlineKeyboardButton.WithCallbackData("⬅️ Назад", $"student_edit_menu_{studentId}") }
                    });
                await _ui.SendScreenAsync(chatId, "Выбери новый предмет:", subjKb, ct);
                break;
            case "price":
                _store.AdminTemps[adminId] = new AdminTemp { State = AdminState.EditStudentPrice, StudentId = studentId };
                await _ui.SendScreenAsync(chatId, "Введи новую стоимость числом (закрепится за учеником и его будущими уроками):",
                    new InlineKeyboardMarkup(new[] { new[] { InlineKeyboardButton.WithCallbackData("❌ Отмена", $"student_view_{studentId}") } }), ct);
                break;
            case "level":
                _store.AdminTemps[adminId] = new AdminTemp { State = AdminState.EditStudentLevel, StudentId = studentId };
                await _ui.SendScreenAsync(chatId, "Введи новый уровень знаний:",
                    new InlineKeyboardMarkup(new[] { new[] { InlineKeyboardButton.WithCallbackData("❌ Отмена", $"student_view_{studentId}") } }), ct);
                break;
            case "bio":
                _store.AdminTemps[adminId] = new AdminTemp { State = AdminState.EditStudentBio, StudentId = studentId };
                await _ui.SendScreenAsync(chatId, "Введи новое описание:",
                    new InlineKeyboardMarkup(new[] { new[] { InlineKeyboardButton.WithCallbackData("❌ Отмена", $"student_view_{studentId}") } }), ct);
                break;
        }
    }

    public async Task UpdateStudentGradeAsync(long chatId, int studentId, string gStr, CancellationToken ct)
    {
        int.TryParse(gStr, out var g);
        await using var db = new BotDbContext(_connectionString);
        var st = await db.Students.FindAsync(new object[] { studentId }, ct);
        if (st == null) return;

        st.Grade = gStr;
        st.Price = BotHelpers.GetPrice(gStr);
        if (g <= 6) st.Subject = "Математика";
        else if (g == 7 || g == 8)
        {
            if (st.Subject != "Алгебра" && st.Subject != "Геометрия") st.Subject = "Алгебра";
        }
        else if (g == 9)
        {
            if (st.Subject != "Алгебра" && st.Subject != "Геометрия" && st.Subject != "Подготовка к ОГЭ")
                st.Subject = "Алгебра";
        }

        var futureLessons = await db.Lessons.Where(l => l.StudentId == st.Id && l.Status == "Scheduled").ToListAsync(ct);
        foreach (var fl in futureLessons)
        {
            fl.Subject = st.Subject;
            fl.Price = st.Price;
        }

        await db.SaveChangesAsync(ct);
        await ShowStudentCardAsync(chatId, st.Id, ct);
    }

    public async Task UpdateStudentSubjectAsync(long chatId, int studentId, string subj, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var st = await db.Students.FindAsync(new object[] { studentId }, ct);
        if (st == null) return;

        st.Subject = subj;
        var futureLessons = await db.Lessons.Where(l => l.StudentId == st.Id && l.Status == "Scheduled").ToListAsync(ct);
        foreach (var fl in futureLessons)
            fl.Subject = st.Subject;

        await db.SaveChangesAsync(ct);
        await ShowStudentCardAsync(chatId, st.Id, ct);
    }

    public async Task UpdateStudentFieldAsync(long chatId, long adminId, int studentId, Action<Student> update, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var st = await db.Students.FindAsync(new object[] { studentId }, ct);
        if (st == null) return;

        update(st);
        await db.SaveChangesAsync(ct);
        _store.AdminTemps.Remove(adminId);
        await ShowStudentCardAsync(chatId, studentId, ct);
    }

    public async Task ShowStudentAdminLessonsAsync(long chatId, int studentId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var st = await db.Students.FindAsync(new object[] { studentId }, ct);
        if (st == null) return;

        var lessons = await db.Lessons
            .Where(l => l.StudentId == studentId)
            .OrderByDescending(l => l.DateTime)
            .Take(20)
            .ToListAsync(ct);

        var rows = new List<InlineKeyboardButton[]>();
        foreach (var l in lessons)
        {
            rows.Add(new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{BotHelpers.FormatDateRu(l.DateTime)} {BotHelpers.FormatTime(l.DateTime)} — {l.Subject} ({BotHelpers.TranslateLessonStatus(l.Status)})",
                    $"lesson_view_{l.Id}")
            });
        }
        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("⬅️ К карточке", $"student_view_{studentId}") });
        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("🏠 Админ-меню", "back_admin_menu") });

        var text = lessons.Count == 0
            ? $"📅 У ученика {st.Name} занятий пока нет."
            : $"📅 Занятия ученика {st.Name}:";

        await _ui.SendScreenAsync(chatId, text, new InlineKeyboardMarkup(rows), ct);
    }

    public async Task DeleteStudentAsync(long chatId, int id, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var st = await db.Students.FindAsync(new object[] { id }, ct);
        if (st == null) return;

        var lessons = await db.Lessons.Where(l => l.StudentId == id || (st.TgId != 0 && l.TgId == st.TgId)).ToListAsync(ct);
        db.Lessons.RemoveRange(lessons);
        db.Students.Remove(st);
        await db.SaveChangesAsync(ct);

        await _ui.SendScreenAsync(chatId, $"🗑 Ученик {st.Name} и все его уроки ({lessons.Count}) удалены из БД.", null, ct);
        await ShowStudentsAsync(chatId, ct);
    }

    public async Task ShowBindTelegramAsync(long chatId, int studentId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var st = await db.Students.FindAsync(new object[] { studentId }, ct);
        if (st == null) return;

        var link = $"https://t.me/{_ui.BotUsername}?start=bind_{st.Id}";
        var text =
            $"🔗 Привязка Telegram для ученика {st.Name}\n\n" +
            $"1) Отправь ученику эту ссылку (он должен нажать и нажать «Старт»):\n{link}\n\n" +
            $"2) Либо нажми кнопку ниже и введи его числовой Telegram ID вручную.";

        var kb = new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData("⌨️ Ввести TG ID вручную", $"student_bind_manual_{st.Id}") },
            new[] { InlineKeyboardButton.WithCallbackData("⬅️ К карточке", $"student_view_{st.Id}") }
        });

        await _ui.SendScreenAsync(chatId, text, kb, ct);
    }

    public async Task BindStudentByTgIdAsync(long chatId, long adminId, int studentId, long tgId, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var st = await db.Students.FindAsync(new object[] { studentId }, ct);
        if (st == null) return;

        st.TgId = tgId;
        var lessons = await db.Lessons.Where(l => l.StudentId == st.Id).ToListAsync(ct);
        foreach (var l in lessons) l.TgId = tgId;
        await db.SaveChangesAsync(ct);

        _store.AdminTemps.Remove(adminId);

        if (tgId != 0)
        {
            try
            {
                await _ui.SendPushAsync(tgId,
                    $"✅ Ваш Telegram привязан к профилю ученика: {st.Name} ({st.Grade} класс, {st.Subject}).",
                    null, ct);
            }
            catch { }
        }

        await ShowStudentCardAsync(chatId, st.Id, ct);
    }

    public async Task SaveManualStudentAsync(long chatId, long adminId, AdminTemp temp, CancellationToken ct)
    {
        await using var db = new BotDbContext(_connectionString);
        var student = new Student
        {
            TgId = 0,
            Name = temp.Name,
            Grade = temp.Grade,
            Subject = temp.Subject,
            Price = temp.Price,
            Level = "Не указано",
            Bio = string.IsNullOrWhiteSpace(temp.Bio) ? "Не указано" : temp.Bio,
            TrialUsed = true,
            TrialConducted = false,
            Status = "Active",
            CreatedAt = DateTime.Now
        };
        db.Students.Add(student);
        await db.SaveChangesAsync(ct);

        _store.AdminTemps.Remove(adminId);
        await ShowStudentCardAsync(chatId, student.Id, ct);
    }

    // ================= ТЕКСТОВЫЙ ВВОД АДМИНА =================

    public async Task<bool> HandleAdminTextAsync(long chatId, long userId, string? text, CancellationToken ct)
    {
        if (!_store.AdminTemps.TryGetValue(userId, out var temp))
            return false;

        if (temp.State == AdminState.AddTemplateTime)
        {
            if (!BotHelpers.TryParseTemplateTime(text, out var ts))
            {
                await _ui.SendScreenAsync(chatId,
                    "❌ Неверный формат. Напиши время как ЧЧ:ММ (например, 16:15), двоеточие обязательно:",
                    new InlineKeyboardMarkup(new[] { new[] { InlineKeyboardButton.WithCallbackData("⬅️ К шаблонам", "sched_templates") } }), ct);
                return true;
            }

            await using var db = new BotDbContext(_connectionString);
            var existing = await db.ScheduleTemplates.Where(t => t.DayOfWeek == temp.DayOfWeek).ToListAsync(ct);
            if (existing.Any(t => Math.Abs((t.TimeOfDay - ts).TotalMinutes) < 60))
            {
                await _ui.SendScreenAsync(chatId,
                    "❌ В этот день уже есть окно, пересекающееся по времени (урок длится 60 минут). Введи другое время:",
                    new InlineKeyboardMarkup(new[] { new[] { InlineKeyboardButton.WithCallbackData("⬅️ К шаблонам", "sched_templates") } }), ct);
                return true;
            }

            db.ScheduleTemplates.Add(new ScheduleTemplate
            {
                DayOfWeek = temp.DayOfWeek,
                TimeOfDay = ts,
                CreatedAt = DateTime.Now
            });
            await db.SaveChangesAsync(ct);
            _store.AdminTemps.Remove(userId);
            await ShowTemplatesAsync(chatId, ct);
            return true;
        }

        if (temp.State == AdminState.AddCustomPrice)
        {
            if (!int.TryParse(text, out var price) || price <= 0)
            {
                await _ui.SendScreenAsync(chatId, "❌ Введи положительное число (например, 800):", null, ct);
                return true;
            }
            temp.Price = price;
            await SaveManualStudentAsync(chatId, userId, temp, ct);
            return true;
        }

        if (temp.State == AdminState.EditLessonTime)
        {
            if (!BotHelpers.TryParseAdminDateTime(text, out var newDt))
            {
                await _ui.SendScreenAsync(chatId,
                    "❌ Неверный формат. Напиши как ДД.ММ.ГГГГ ЧЧ:ММ (например, 27.12.2026 16:15):",
                    new InlineKeyboardMarkup(new[] { new[] { InlineKeyboardButton.WithCallbackData("⬅️ К уроку", $"lesson_view_{temp.LessonId}") } }), ct);
                return true;
            }

            await using var db = new BotDbContext(_connectionString);
            var lesson = await db.Lessons.FindAsync(new object[] { temp.LessonId }, ct);
            if (lesson == null)
            {
                _store.AdminTemps.Remove(userId);
                await ShowAllLessonsAsync(chatId, ct);
                return true;
            }

            if (BotHelpers.HasConflict(db, newDt, excludeLessonId: lesson.Id))
            {
                await _ui.SendScreenAsync(chatId,
                    "❌ В это время у вас уже есть урок (или заявка), либо уроки пересекаются (длительность 60 минут). Введи другое время:",
                    new InlineKeyboardMarkup(new[] { new[] { InlineKeyboardButton.WithCallbackData("⬅️ К уроку", $"lesson_view_{lesson.Id}") } }), ct);
                return true;
            }

            lesson.DateTime = newDt;
            lesson.ReminderSent = false;
            lesson.StartNotified = false;
            lesson.EndNotified = false;
            await db.SaveChangesAsync(ct);
            _store.AdminTemps.Remove(userId);

            if (lesson.TgId != 0)
            {
                await _ui.SendPushAsync(lesson.TgId,
                    $"🔄 Время вашего урока изменено: {BotHelpers.FormatDateRu(newDt)} в {BotHelpers.FormatTime(newDt)} ({BotHelpers.GetWeekdayRu(newDt.DayOfWeek)}).",
                    null, ct);
            }

            await ShowLessonCardAsync(chatId, lesson.Id, ct);
            return true;
        }

        if (temp.State == AdminState.AddStudentName)
        {
            if (!BotHelpers.IsValidName(text))
            {
                await _ui.SendScreenAsync(chatId, "❌ Имя должно состоять только из букв. Введи ещё раз:",
                    new InlineKeyboardMarkup(new[] { new[] { InlineKeyboardButton.WithCallbackData("⬅️ К ученикам", "admin_students") } }), ct);
                return true;
            }
            temp.Name = text!.Trim();
            temp.State = AdminState.AddStudentGrade;

            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData("1", "add_grade_1"), InlineKeyboardButton.WithCallbackData("2", "add_grade_2"), InlineKeyboardButton.WithCallbackData("3", "add_grade_3") },
                new[] { InlineKeyboardButton.WithCallbackData("4", "add_grade_4"), InlineKeyboardButton.WithCallbackData("5", "add_grade_5"), InlineKeyboardButton.WithCallbackData("6", "add_grade_6") },
                new[] { InlineKeyboardButton.WithCallbackData("7", "add_grade_7"), InlineKeyboardButton.WithCallbackData("8", "add_grade_8"), InlineKeyboardButton.WithCallbackData("9", "add_grade_9") },
                new[] { InlineKeyboardButton.WithCallbackData("⬅️ К ученикам", "admin_students") }
            });
            await _ui.SendScreenAsync(chatId, "Выбери класс ученика:", kb, ct);
            return true;
        }

        if (temp.State == AdminState.AddStudentBio)
        {
            temp.Bio = string.IsNullOrWhiteSpace(text) ? "Не указано" : text.Trim();
            temp.State = AdminState.AddStudentConfirmPrice;
            var kb = new InlineKeyboardMarkup(new[]
            {
                new[] { InlineKeyboardButton.WithCallbackData($"✅ Подтвердить стоимость ({temp.Price} ₽)", "add_confirm_price") },
                new[] { InlineKeyboardButton.WithCallbackData("✏️ Изменить стоимость", "add_change_price") }
            });
            await _ui.SendScreenAsync(chatId,
                $"Ученик: {temp.Name}, {temp.Grade} класс, {temp.Subject}.\nСтоимость: {temp.Price} ₽. Подтверди или измени:",
                kb, ct);
            return true;
        }

        if (temp.State == AdminState.EditStudentName)
        {
            if (!BotHelpers.IsValidName(text))
            {
                await _ui.SendScreenAsync(chatId, "❌ Только буквы. Введи имя ещё раз:", null, ct);
                return true;
            }
            await UpdateStudentFieldAsync(chatId, userId, temp.StudentId, s => s.Name = text!.Trim(), ct);
            return true;
        }

        if (temp.State == AdminState.EditStudentPrice)
        {
            if (!int.TryParse(text, out var newPrice) || newPrice <= 0)
            {
                await _ui.SendScreenAsync(chatId, "❌ Введи положительное число (например, 800):", null, ct);
                return true;
            }
            await using var db = new BotDbContext(_connectionString);
            var st = await db.Students.FindAsync(new object[] { temp.StudentId }, ct);
            if (st != null)
            {
                st.Price = newPrice;
                var futureLessons = await db.Lessons.Where(l => l.StudentId == st.Id && l.Status == "Scheduled").ToListAsync(ct);
                foreach (var fl in futureLessons) fl.Price = newPrice;
                await db.SaveChangesAsync(ct);
            }
            _store.AdminTemps.Remove(userId);
            await ShowStudentCardAsync(chatId, temp.StudentId, ct);
            return true;
        }

        if (temp.State == AdminState.EditStudentLevel)
        {
            await UpdateStudentFieldAsync(chatId, userId, temp.StudentId, s => s.Level = text!.Trim(), ct);
            return true;
        }

        if (temp.State == AdminState.EditStudentBio)
        {
            await UpdateStudentFieldAsync(chatId, userId, temp.StudentId, s => s.Bio = text!.Trim(), ct);
            return true;
        }

        if (temp.State == AdminState.BindStudentTgId)
        {
            if (!long.TryParse(text?.Trim(), out var tgId) || tgId <= 0)
            {
                await _ui.SendScreenAsync(chatId, "❌ Введи числовой Telegram ID (только цифры):", null, ct);
                return true;
            }
            await BindStudentByTgIdAsync(chatId, userId, temp.StudentId, tgId, ct);
            return true;
        }

        if (temp.State == AdminState.ManualBookTime)
        {
            if (!BotHelpers.TryParseAdminDateTime(text, out var dt))
            {
                await _ui.SendScreenAsync(chatId,
                    "❌ Неверный формат. Напиши ДД.ММ.ГГГГ ЧЧ:ММ (например, 27.12.2026 16:15):",
                    new InlineKeyboardMarkup(new[] { new[] { InlineKeyboardButton.WithCallbackData("⬅️ К ученику", $"student_view_{temp.StudentId}") } }), ct);
                return true;
            }

            await using var db = new BotDbContext(_connectionString);
            if (BotHelpers.HasConflict(db, dt))
            {
                await _ui.SendScreenAsync(chatId,
                    "❌ В это время уже есть урок или заявка (урок 60 минут). Введи другое время:",
                    new InlineKeyboardMarkup(new[] { new[] { InlineKeyboardButton.WithCallbackData("⬅️ К ученику", $"student_view_{temp.StudentId}") } }), ct);
                return true;
            }

            var st = await db.Students.FindAsync(new object[] { temp.StudentId }, ct);
            if (st == null)
            {
                _store.AdminTemps.Remove(userId);
                return true;
            }

            db.Lessons.Add(new Lesson
            {
                StudentId = st.Id,
                TgId = st.TgId,
                StudentName = st.Name,
                DateTime = dt,
                Subject = st.Subject,
                Price = st.Price,
                IsTrial = false,
                Status = "Scheduled",
                ReminderSent = false,
                StartNotified = false,
                EndNotified = false,
                CreatedAt = DateTime.Now
            });
            await db.SaveChangesAsync(ct);
            _store.AdminTemps.Remove(userId);

            if (st.TgId != 0)
            {
                await _ui.SendPushAsync(st.TgId,
                    $"📅 Преподаватель записал вас на урок: {BotHelpers.FormatDateRu(dt)} в {BotHelpers.FormatTime(dt)} ({BotHelpers.GetWeekdayRu(dt.DayOfWeek)}).",
                    null, ct);
            }

            await ShowStudentCardAsync(chatId, st.Id, ct);
            return true;
        }

        return false;
    }
}
using Microsoft.EntityFrameworkCore;
using Telegram.Bot;
using Telegram.Bot.Types.ReplyMarkups;
using TutorBot.Data;
using TutorBot.Helpers;
using TutorBot.Models;

namespace TutorBot.Services;

public class ReminderService
{
    private readonly ITelegramBotClient _bot;
    private readonly UiService _ui;
    private readonly string _connectionString;
    private readonly long _adminId;

    public ReminderService(ITelegramBotClient bot, UiService ui, string connectionString, long adminId)
    {
        _bot = bot;
        _ui = ui;
        _connectionString = connectionString;
        _adminId = adminId;
    }

    private static int GetDurationMinutes(Lesson l) => (BotHelpers.TestTrialOneMinute && l.IsTrial) ? 1 : 60;
    private static int GetReminderMinutes(Lesson l) => (BotHelpers.TestTrialOneMinute && l.IsTrial) ? 1 : 30;

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var db = new BotDbContext(_connectionString);
                var now = DateTime.Now;

                var lessons = await db.Lessons
                    .Where(l => l.Status == "Scheduled" && (!l.ReminderSent || !l.StartNotified || !l.EndNotified))
                    .ToListAsync(ct);

                var changed = false;

                foreach (var l in lessons)
                {
                    var duration = GetDurationMinutes(l);
                    var reminderMins = GetReminderMinutes(l);
                    var when = $"{BotHelpers.FormatDateRu(l.DateTime)} в {BotHelpers.FormatTime(l.DateTime)} ({BotHelpers.GetWeekdayRu(l.DateTime.DayOfWeek)})";

                    // 1) Напоминание до начала
                    if (!l.ReminderSent && l.DateTime > now && l.DateTime <= now.AddMinutes(reminderMins))
                    {
                        var minsText = (BotHelpers.TestTrialOneMinute && l.IsTrial) ? "1 минуту" : "30 минут";

                        if (l.TgId != 0)
                        {
                            await _ui.SendPushAsync(l.TgId,
                                $"🔔 Напоминание: ваш урок начнётся через {minsText} — {when}.",
                                null, ct);
                        }

                        await _ui.SendPushAsync(_adminId,
                            $"🔔 Напоминание: через {minsText} урок у ученика {l.StudentName} — {when}.",
                            null, ct);

                        l.ReminderSent = true;
                        changed = true;
                    }

                    // 2) Старт урока (в момент начала)
                    if (!l.StartNotified && l.DateTime <= now && now < l.DateTime.AddMinutes(duration))
                    {
                        var startText = "🚀 Урок начался! Заходите быстрее на занятие!";
                        if (l.IsTrial)
                            startText = "🚀 Пробный урок начался! Заходите быстрее на занятие!";

                        if (l.TgId != 0)
                        {
                            await _ui.SendPushAsync(l.TgId, startText, null, ct);
                        }

                        await _ui.SendPushAsync(_adminId,
                            $"🚀 Урок начался! Ученик: {l.StudentName} ({l.Subject}), {when}.",
                            null, ct);

                        l.StartNotified = true;
                        changed = true;
                    }

                    // 3) Окончание урока — пуш админу с кнопкой подтверждения
                    if (!l.EndNotified && now >= l.DateTime.AddMinutes(duration))
                    {
                        var typeLabel = l.IsTrial ? "Пробный урок" : "Урок";
                        var endText =
                            $"⏰ {typeLabel} завершился!\n\n" +
                            $"👤 Ученик: {l.StudentName}\n" +
                            $"📚 Предмет: {l.Subject}\n" +
                            $"🕒 Время: {when}\n\n" +
                            $"Подтверди, что урок был проведён:";

                        var kb = new InlineKeyboardMarkup(new[]
                        {
                            new[] { InlineKeyboardButton.WithCallbackData("✅ Урок проведён", $"lesson_complete_{l.Id}") },
                            new[] { InlineKeyboardButton.WithCallbackData("⬅️ К занятиям", "sched_lessons") }
                        });

                        await _ui.SendPushAsync(_adminId, endText, kb, ct);

                        l.EndNotified = true;
                        changed = true;
                    }
                }

                if (changed)
                    await db.SaveChangesAsync(ct);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка напоминаний: {ex.Message}");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
            }
            catch (TaskCanceledException)
            {
                break;
            }
        }
    }
}
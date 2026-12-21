using System.IO;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types.Enums;
using TutorBot.Data;
using TutorBot.Models;
using TutorBot.Services;

// === НАСТРОЙКИ ИЗ ПЕРЕМЕННЫХ ОКРУЖЕНИЯ ===
var botToken = (Environment.GetEnvironmentVariable("BOT_TOKEN") ?? "8305333100:AAHjZtVhzP0moEtsRpYpzNBrmQKMkWvtEZU").Trim();
var adminId = long.Parse((Environment.GetEnvironmentVariable("ADMIN_ID") ?? "1628643464").Trim());

var connectionString = Environment.GetEnvironmentVariable("CONNECTION_STRING") ?? "Data Source=db/tutorbot.db";
var resetDb = string.Equals(Environment.GetEnvironmentVariable("RESET_DB") ?? "false", "true", StringComparison.OrdinalIgnoreCase);

// Прокси только если реально задан непустым (на сервере в Нидерландах не задан -> прямое подключение)
var proxyUrl = Environment.GetEnvironmentVariable("PROXY_URL");

// Автоматически создаём папку под файл SQLite (например, /app/data или db)
var dataSource = connectionString.Replace("Data Source=", "", StringComparison.OrdinalIgnoreCase).Split(';')[0].Trim();
var dbDir = Path.GetDirectoryName(dataSource);
if (!string.IsNullOrWhiteSpace(dbDir))
{
    Directory.CreateDirectory(dbDir);
}
else
{
    Directory.CreateDirectory("db");
}

// === ПОДКЛЮЧЕНИЕ К БД ===
bool dbReady = false;
for (int attempt = 1; attempt <= 10; attempt++)
{
    try
    {
        await using var db = new BotDbContext(connectionString);
        if (resetDb)
        {
            await db.Database.EnsureDeletedAsync();
            await db.Database.EnsureCreatedAsync();
            Console.WriteLine("База данных TutorBotDb пересоздана и готова!");
        }
        else
        {
            await db.Database.EnsureCreatedAsync();
            Console.WriteLine("База данных TutorBotDb готова (данные сохранены)!");
        }
        dbReady = true;
        break;
    }
    catch (Exception ex) when (attempt < 10)
    {
        Console.WriteLine($"БД ещё не готова (попытка {attempt}/10): {ex.Message}");
        await Task.Delay(3000);
    }
}
if (!dbReady)
{
    Console.WriteLine("Не удалось подключиться к БД. Выход.");
    return;
}

// === HTTP-КЛИЕНТ (С ПРОКСИ ИЛИ БЕЗ) ===
HttpClient httpClient;
if (!string.IsNullOrWhiteSpace(proxyUrl))
{
    var proxy = new WebProxy(proxyUrl);
    var handler = new SocketsHttpHandler { Proxy = proxy, UseProxy = true };
    httpClient = new HttpClient(handler);
    Console.WriteLine($"Используется прокси: {proxyUrl}");
}
else
{
    httpClient = new HttpClient();
    Console.WriteLine("Прокси не используется (прямое подключение).");
}

var botClient = new TelegramBotClient(botToken, httpClient);
using var cts = new CancellationTokenSource();

await botClient.DeleteWebhook(cancellationToken: cts.Token);
var me = await botClient.GetMe(cancellationToken: cts.Token);

// === СЕРВИСЫ ===
var store = new SessionStore();
var ui = new UiService(botClient, store, connectionString, adminId, me.Username!);
var calendar = new CalendarService(botClient, ui, store, connectionString, adminId);
var studentService = new StudentService(botClient, ui, calendar, store, connectionString, adminId);
var adminService = new AdminService(botClient, ui, calendar, store, connectionString, adminId);
var reminderService = new ReminderService(botClient, ui, connectionString, adminId);
var updateHandler = new UpdateHandler(botClient, ui, calendar, studentService, adminService, store, adminId);

var receiverOptions = new ReceiverOptions
{
    AllowedUpdates = new[] { UpdateType.Message, UpdateType.CallbackQuery }
};

botClient.StartReceiving(
    updateHandler.HandleUpdateAsync,
    updateHandler.HandleErrorAsync,
    receiverOptions,
    cts.Token);

// Запуск напоминаний в фоне
_ = Task.Run(() => reminderService.RunAsync(cts.Token));

Console.WriteLine($"Бот @{me.Username} запущен! Нажми Ctrl+C для остановки.");
await Task.Delay(Timeout.Infinite, cts.Token);

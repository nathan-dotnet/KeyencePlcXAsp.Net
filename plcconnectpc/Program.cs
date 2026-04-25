using PickToLightApi.BackgroundServices;
using PickToLightApi.Hubs;
using PickToLightApi.Services;

var builder = WebApplication.CreateBuilder(args);

// ─── Services ─────────────────────────────────────────────────────────────────

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new()
    {
        Title       = "Pick-To-Light API",
        Version     = "v1",
        Description = "ASP.NET Core 10 API for Keyence KV PLC pick-to-light system"
    });
});

// PLC core services
builder.Services.AddSingleton<PlcService>();
builder.Services.AddSingleton<PlcStateCache>();
builder.Services.AddSingleton<PickToLightService>();

// Background polling (500ms cycle)
builder.Services.AddHostedService<PlcPollingService>();

// SignalR for real-time push
builder.Services.AddSignalR();

// CORS — allow your frontend origin
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
    {
        policy
            .WithOrigins(
                builder.Configuration.GetSection("Cors:AllowedOrigins")
                       .Get<string[]>() ?? new[] { "http://localhost:3000", "http://localhost:5173" }
            )
            .AllowAnyMethod()
            .AllowAnyHeader()
            .AllowCredentials();   // needed for SignalR
    });
});

// ─── App pipeline ─────────────────────────────────────────────────────────────

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "Pick-To-Light API v1");
    c.RoutePrefix = "swagger";
});

app.UseCors("Frontend");
app.UseAuthorization();

app.MapControllers();
app.MapHub<PlcHub>("/plchub");   // SignalR endpoint

// Redirect root to Swagger
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

app.Run();
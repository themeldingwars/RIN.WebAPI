using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using RIN.Core.Config;
using RIN.Core.DB;
using RIN.Core.DB.SDB;
using RIN.Core.Hosting;
using RIN.WebAPI.Models;
using RIN.WebAPI.Models.Config;
using RIN.WebAPI.Security;
using RIN.WebAPI.Utils;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;
using Serilog.Templates;

var loggerExpression = new ExpressionTemplate("{@t:HH:mm:ss} [{@l:u4}] [{Substring(SourceContext, LastIndexOf(SourceContext, '.') + 1)}] {@m}\n{@x}");
Log.Logger = new LoggerConfiguration()
            .Enrich.FromLogContext()
            .WriteTo.Console()
            .WriteTo.File(loggerExpression, "./logs/log-.txt", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 5)
            .WriteTo.File(new CompactJsonFormatter(), "./logs/log-.json", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 5)
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
            .CreateBootstrapLogger();

var builder = WebApplication.CreateBuilder(args);
builder.AddRinObservability();

builder.Host.UseSerilog((ctx, services, cfg) =>
{
    cfg
       .ReadFrom.Configuration(ctx.Configuration)
       .ReadFrom.Services(services).Enrich.FromLogContext()
       .WriteTo.Console()
       .WriteTo.File(loggerExpression, "./logs/log-.txt",
            rollingInterval: RollingInterval.Day,
            retainedFileCountLimit: 5)
       .WriteTo.File(new CompactJsonFormatter(), "./logs/log-.json", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 5)
       .WriteToOpenTelemetryIfEnabled(ctx.Configuration)
       .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning);
});

builder.Services.AddControllers().AddJsonOptions(options =>
{
    //options.JsonSerializerOptions.IgnoreNullValues       = true;
    options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});

builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = actionContext => new TmwBadRequestObjectResult(actionContext.ModelState);
});

// Config sections
builder.Services.Configure<WebApiConfigSettings>(builder.Configuration.GetSection(WebApiConfigSettings.NAME));
builder.Services.Configure<DevServerSettings>(builder.Configuration.GetSection(DevServerSettings.NAME));
builder.Services.Configure<ServerDefaultsSettings>(builder.Configuration.GetSection(ServerDefaultsSettings.NAME));
builder.Services.Configure<DbConnectionSettings>(builder.Configuration.GetSection(DbConnectionSettings.NAME));
CurrencyExchangeSettings.Register(builder.Services, builder.Configuration);
TwoStepSettings.Register(builder.Services, builder.Configuration);

// Add services to the container.
builder.Services.AddSingleton<DB>();
builder.Services.AddSingleton<SDB>();
builder.Services.AddSingleton<StoreCatalog>();
builder.Services.AddSingleton<TwoStepCrypto>();
builder.Services.AddSingleton<TwoStepTries>();
builder.Services.AddSingleton<TwoStep>();
builder.Services.AddSingleton<TrustedDevices>();

builder.Services.AddControllers();
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

app.UseTmwExceptionHandler();

app.MapStreamingAssets();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment()) {
    app.UseSwagger();
    app.UseSwaggerUI();
    app.MapFallbackToController("CatchAll", "Operator");
}

app.UseHttpsRedirection();

app.UseAuthorization();

app.UseSerilogRequestLogging();

app.MapRinHealthChecks();
app.MapControllers();

app.Run();
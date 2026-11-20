using eShop.Assistant;
using eShop.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.Configure<AssistantOptions>(builder.Configuration.GetSection(AssistantOptions.Section));

var app = builder.Build();

app.MapDefaultEndpoints();

app.Run();

public partial class Program;

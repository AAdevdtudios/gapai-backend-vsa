using Core.Config;
using Core.Extensions;

var builder = WebApplication.CreateBuilder(args);
DotEnvLoader.Load(builder.Environment.ContentRootPath);
builder.Configuration.AddEnvironmentVariables();

builder.AddCoreServices();

var app = builder.Build();

app.UseCoreApp();

app.Run();

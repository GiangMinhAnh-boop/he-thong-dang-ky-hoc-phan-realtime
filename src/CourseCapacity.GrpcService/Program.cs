using CourseCapacity.GrpcService.Services;
using Microsoft.AspNetCore.Server.Kestrel.Core;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenLocalhost(5101, listen =>
        listen.Protocols = HttpProtocols.Http2);
});

builder.Services.AddSingleton<CourseCapacityStore>();
builder.Services.AddGrpc();

var app = builder.Build();
app.MapGrpcService<CapacityService>();

app.Run();
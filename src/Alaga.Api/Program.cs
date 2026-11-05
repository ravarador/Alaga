using Alaga.Api.Status;
using Alaga.Data;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddSqlServerDbContext<AlagaDbContext>(AlagaDbContext.ConnectionName);
builder.Services.AddAlagaIdentitySchema();
builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.MapDefaultEndpoints();
app.MapStatusEndpoints();

app.Run();

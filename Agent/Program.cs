var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

var history = new List<string>();

app.MapPost("/api/message", IResult (Message m) =>
    {
        Console.WriteLine($"Received message: {m.Text}");
        return TypedResults.Ok(new MessageResponse { Answer = m.Text });
    })
    .WithName("Message");

app.Run();

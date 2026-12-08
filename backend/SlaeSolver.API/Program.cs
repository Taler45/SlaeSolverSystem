using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using SlaeSolver.DataAccess.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using SlaeSolver.API.Infrastructure;
using SlaeSolver.API.Workers;
using SlaeSolver.BLL.Execution;
using SlaeSolver.BLL.Options;
using SlaeSolver.BLL.Security;
using SlaeSolver.BLL.Services.Admin;
using SlaeSolver.BLL.Services.Auth;
using SlaeSolver.BLL.Services.Tasks;
using SlaeSolver.BLL.Storage;
using SlaeSolver.DataAccess.Repositories;
using SlaeSolver.Domain.Repositories;

DotNetEnv.Env.TraversePath().Load();

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;

builder.Services.AddDbContext<SlaeSolverContext>(
    option => option.UseNpgsql(configuration.GetConnectionString(nameof(SlaeSolverContext)))
);
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<ITaskRepository, TaskRepository>();
builder.Services.AddSingleton<IPasswordHasher, PasswordHasher>();
builder.Services.AddTransient<IJWTProvider, JWTProvider>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddSingleton<IFileStorage, S3FileStorage>();
builder.Services.AddScoped<ITaskService, TaskService>();
builder.Services.AddSingleton<RunningTasksRegistry>();
builder.Services.AddSingleton<TaskQueueSignal>();
builder.Services.AddScoped<IAdminRepository, AdminRepository>();
builder.Services.AddScoped<IAdminService, AdminService>();
builder.Services.AddSingleton<IAmazonS3>(sp => new AmazonS3Client(
    new AmazonS3Config
    {
        ServiceURL = configuration["Storage:ServiceUrl"],
        ForcePathStyle = true,
        RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
        ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED 
    }
));

builder.Services.AddHostedService<TaskExecutor>();

builder.Services.Configure<JWTOptions>(builder.Configuration.GetSection("Jwt"));
builder.Services.Configure<LimitsOptions>(builder.Configuration.GetSection("Limits"));
builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection("Storage"));
builder.Services.Configure<SolverOptions>(builder.Configuration.GetSection("Solver"));
builder.Services.Configure<ServerOptions>(builder.Configuration.GetSection("Server"));

if (string.IsNullOrWhiteSpace(configuration["Jwt:SecretKey"]))
{
    throw new InvalidOperationException("Не задано Jwt:SecretKey");
}

if (string.IsNullOrWhiteSpace(configuration["Server:InternalApiKey"]))
{
    throw new InvalidOperationException("Не задано Server:InternalApiKey");
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes(builder.Configuration["Jwt:SecretKey"]!)),
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromMinutes(1),
        ValidateAudience = false,
        ValidateIssuer = false
    });



builder.Services.AddAuthorization();
builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<SlaeSolverContext>().Database.Migrate();
}

app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();
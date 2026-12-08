using System.Net;
using LoadBalancer.API.Models;
using LoadBalancer.API.Options;
using LoadBalancer.API.Services;
using Microsoft.Extensions.Options;

namespace LoadBalancer.API.Workers;

public class AutoScaler : BackgroundService
{
    private readonly ServerRegistry _registry;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly AutoScalingOptions _options;
    private readonly ILogger<AutoScaler> _logger;

    private DateTime? _busySince;
    private DateTime _lastAction = DateTime.MinValue;
    private readonly Dictionary<string, DateTime> _idleSince = new();

    public AutoScaler(ServerRegistry registry, IHttpClientFactory httpClientFactory,
        IOptions<AutoScalingOptions> options, ILogger<AutoScaler> logger)
    {
        _registry = registry;
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await CheckAsync();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Помилка автомасштабування");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task CheckAsync()
    {
        var now = DateTime.UtcNow;
        var alive = _registry.Snapshot().Where(s => s.IsAlive).ToList();
        if (alive.Count == 0)
        {
            return;
        }

        UpdateBusyTime(alive, now);
        UpdateIdleTimes(alive, now);

        if (IsCooldown(now))
        {
            return;
        }

        if (AllBusyLongEnough(now))
        {
            await TryScaleUpAsync(alive, now);
        }
        else
        {
            await TryScaleDownAsync(now);
        }
    }

    private void UpdateBusyTime(List<ServerStatusDto> alive, DateTime now)
    {
        bool allBusy = alive.All(s => s.FreeSlots == 0);

        if (!allBusy)
        {
            _busySince = null;
        }
        else if (_busySince == null)
        {
            _busySince = now;
        }
    }

    private void UpdateIdleTimes(List<ServerStatusDto> alive, DateTime now)
    {
        foreach (var id in _options.ExtraServers)
        {
            var server = alive.FirstOrDefault(s => s.ServerId == id);

            if (server == null || server.ActiveTasks > 0)
            {
                _idleSince.Remove(id);
            }
            else
            {
                _idleSince.TryAdd(id, now);
            }
        }
    }

    private bool IsCooldown(DateTime now)
    {
        return now - _lastAction < TimeSpan.FromSeconds(_options.CooldownSeconds);
    }

    private bool AllBusyLongEnough(DateTime now)
    {
        return _busySince != null && now - _busySince >= TimeSpan.FromSeconds(_options.ScaleUpAfterSeconds);
    }

    private async Task TryScaleUpAsync(List<ServerStatusDto> alive, DateTime now)
    {
        foreach (var id in _options.ExtraServers)
        {
            bool isRunning = alive.Any(s => s.ServerId == id);
            if (isRunning)
            {
                continue;
            }

            await SendToDockerAsync(id, "start");
            _lastAction = now;
            _busySince = null;
            _logger.LogWarning("Усі сервери зайняті — запускаю {Id}", id);
            return;
        }
    }

    private async Task TryScaleDownAsync(DateTime now)
    {
        foreach (var id in _options.ExtraServers)
        {
            if (!_idleSince.TryGetValue(id, out var idleFrom))
            {
                continue;
            }

            if (now - idleFrom < TimeSpan.FromSeconds(_options.ScaleDownAfterSeconds))
            {
                continue;
            }

            await SendToDockerAsync(id, "stop");
            _idleSince.Remove(id);
            _lastAction = now;
            _logger.LogWarning("{Id} простоює — зупиняю", id);
            return;
        }
    }

    private async Task SendToDockerAsync(string serverId, string action)
    {
        var client = _httpClientFactory.CreateClient("docker");
        using var response = await client.PostAsync($"containers/slae-{serverId}/{action}", null);

        if (response.StatusCode != HttpStatusCode.NotModified)
        {
            response.EnsureSuccessStatusCode();
        }
    }
}
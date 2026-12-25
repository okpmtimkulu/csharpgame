using System.Reflection;
using System.Text.Json;
using Kestrel.Bank;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;

namespace GoLive.Studio.Hosting;

/// <param name="Trigger">timer or serviceBus.</param>
public sealed record FunctionInfo(string Name, string Trigger, string Source, string? Subscription);

/// <summary>
/// Runs classes written for the Azure Functions isolated worker, by reading the same attributes the real host reads.
/// Supports timer and Service Bus triggers.
/// </summary>
public sealed class FunctionsHost(IServiceProvider services, Telemetry telemetry, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly List<(FunctionInfo Info, MethodInfo Method)> _functions = [];

    public IReadOnlyList<FunctionInfo> Functions => [.. _functions.Select(f => f.Info)];

    internal static IEnumerable<Type> FindFunctionTypes(Assembly assembly) =>
        assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && t.GetMethods().Any(m => m.GetCustomAttribute<FunctionAttribute>() is not null));

    internal void Register(Assembly assembly)
    {
        foreach (var type in FindFunctionTypes(assembly))
            foreach (var method in type.GetMethods())
            {
                if (method.GetCustomAttribute<FunctionAttribute>() is not { } function) continue;
                foreach (var parameter in method.GetParameters())
                {
                    if (parameter.GetCustomAttribute<TimerTriggerAttribute>() is { } timer)
                        _functions.Add((new FunctionInfo(function.Name, "timer", timer.Schedule, null), method));
                    if (parameter.GetCustomAttribute<ServiceBusTriggerAttribute>() is { } bus)
                        _functions.Add((new FunctionInfo(function.Name, "serviceBus", bus.TopicName ?? bus.QueueName ?? "", bus.SubscriptionName), method));
                }
            }
    }

    public async Task DeliverAsync(string topic, string json, CancellationToken ct = default)
    {
        var delivered = new List<string>();
        string? error = null;
        foreach (var (info, method) in _functions.Where(f => f.Info.Trigger == "serviceBus" && f.Info.Source == topic))
        {
            try
            {
                await InvokeAsync(method, parameter => JsonSerializer.Deserialize(json, parameter.ParameterType, Json), ct);
                delivered.Add(info.Name);
            }
            catch (Exception e)
            {
                error = $"{info.Name}: {e.GetType().Name}: {e.Message}";
            }
        }
        telemetry.Add(new BusMessage(topic, json, clock.GetUtcNow().UtcDateTime, delivered, error));
        if (error is not null) throw new InvalidOperationException(error);
    }

    public async Task RunTimerAsync(string name, CancellationToken ct = default)
    {
        var (_, method) = _functions.FirstOrDefault(f => f.Info.Name == name && f.Info.Trigger == "timer");
        if (method is null) throw new InvalidOperationException($"There is no timer function called '{name}'.");
        await InvokeAsync(method, _ => new TimerInfo { ScheduleStatus = new ScheduleStatus { Last = clock.GetUtcNow().UtcDateTime } }, ct);
    }

    private async Task InvokeAsync(MethodInfo method, Func<ParameterInfo, object?> trigger, CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        var target = method.IsStatic ? null : ActivatorUtilities.CreateInstance(scope.ServiceProvider, method.DeclaringType!);
        var arguments = method.GetParameters().Select(p =>
            p.ParameterType == typeof(CancellationToken) ? ct
            : p.GetCustomAttributes().Any(a => a is TimerTriggerAttribute or ServiceBusTriggerAttribute) ? trigger(p)
            : p.ParameterType == typeof(FunctionContext) ? null
            : scope.ServiceProvider.GetRequiredService(p.ParameterType)).ToArray();
        try
        {
            var result = method.Invoke(target, BindingFlags.DoNotWrapExceptions, null, arguments, null);
            if (result is Task task) await task;
            else if (result is ValueTask value) await value;
        }
        finally
        {
            if (target is IAsyncDisposable a) await a.DisposeAsync();
            else (target as IDisposable)?.Dispose();
        }
    }
}

/// <summary>The bank's side of Service Bus. Delivery is at least once, so now and then a message arrives twice.</summary>
internal sealed class ServiceBusPublisher(FunctionsHost functions, BankHostOptions options) : IEventPublisher
{
    private static int _published;

    public async Task PublishAsync(string topic, object message, CancellationToken ct = default)
    {
        var trace = ActiveTrace.Current;
        var start = trace?.Elapsed ?? 0;
        var json = JsonSerializer.Serialize(message, message.GetType(), JsonSerializerOptions.Web);
        trace?.Add("event", topic, "service-bus", start, detail: json);

        if (!options.Live)
        {
            await functions.DeliverAsync(topic, json, ct);
            return;
        }

        var copies = Interlocked.Increment(ref _published) % 5 == 0 ? 2 : 1;
        _ = Task.Run(async () =>
        {
            ActiveTrace.Current = null;
            for (var i = 0; i < copies; i++)
            {
                try { await functions.DeliverAsync(topic, json, CancellationToken.None); }
                catch (InvalidOperationException) { /* recorded in telemetry by DeliverAsync */ }
            }
        }, CancellationToken.None);
    }
}

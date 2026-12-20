using FinTrack.Budget.Application;
using FinTrack.Budget.Application.Settings;
using FinTrack.Budget.Contracts.V1.Settings;
using Mediator;

namespace FinTrack.Accounts.Infrastructure.IntegrationTests;

/// <summary>
/// The test's stand-in for the host's mediator (plan 2 step 16): it answers Budget's <see cref="GetOwnerSettings"/> through Budget's real
/// handler and state loader, for the owner of the scope, as the Api's mediator will. Any other message is a bug in the test and throws.
/// </summary>
internal sealed class BudgetSettingsSender(BudgetStateLoader loader) : ISender
{
    public async ValueTask<TResponse> Send<TResponse>(IQuery<TResponse> query, CancellationToken cancellationToken = default)
    {
        if (query is not GetOwnerSettings settings)
        {
            throw Unexpected(query);
        }

        object answer = await new GetOwnerSettingsHandler(loader).Handle(settings, cancellationToken);
        return (TResponse)answer;
    }

    public ValueTask<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default) => throw Unexpected(request);

    public ValueTask<TResponse> Send<TResponse>(ICommand<TResponse> command, CancellationToken cancellationToken = default) => throw Unexpected(command);

    public ValueTask<object?> Send(object message, CancellationToken cancellationToken = default) => throw Unexpected(message);

    public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamQuery<TResponse> query, CancellationToken cancellationToken = default) => throw Unexpected(query);

    public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default) => throw Unexpected(request);

    public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamCommand<TResponse> command, CancellationToken cancellationToken = default) => throw Unexpected(command);

    public IAsyncEnumerable<object?> CreateStream(object message, CancellationToken cancellationToken = default) => throw Unexpected(message);

    private static InvalidOperationException Unexpected(object? message) =>
        new($"The test sender answers GetOwnerSettings only, not {message?.GetType().Name}.");
}

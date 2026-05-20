using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace N1Guard;

/// <summary>
/// Interceptor Scoped que detecta N+1 queries por escopo DI.
/// Development: lança PerformanceThresholdException (fail fast, detecta cedo).
/// Production:  LogCritical com StackTrace — não interrompe o fluxo.
/// </summary>
public sealed class InterceptorDePerformanceN1(
    ContadorDeQueriesPorEscopo contador,
    IConfiguration configuracao,
    ILogger<InterceptorDePerformanceN1> logger) : DbCommandInterceptor
{
    private int Limite =>
        int.TryParse(configuracao["N1Guard:QueryLimit"], out var v) ? v : 15;

    private bool IsDesenvolvimento()
    {
        var env = configuracao["ASPNETCORE_ENVIRONMENT"]
               ?? configuracao["AMBIENTE"]
               ?? string.Empty;

        return string.Equals(env, "Development", StringComparison.OrdinalIgnoreCase)
            || string.Equals(env, "Dev", StringComparison.OrdinalIgnoreCase);
    }

    private void VerificarLimite()
    {
        var total = contador.Incrementar();
        if (total <= Limite) return;

        if (IsDesenvolvimento())
            throw new PerformanceThresholdException(total, Limite);

        // Prod: log crítico sem interromper o fluxo
        logger.LogCritical(
            "N+1 detectado: {Total} queries no escopo (limite = {Limite}). StackTrace: {Stack}",
            total, Limite, Environment.StackTrace);
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        VerificarLimite();
        return new ValueTask<DbDataReader>(result);
    }

    public override DbDataReader ReaderExecuted(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result)
    {
        VerificarLimite();
        return result;
    }

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        VerificarLimite();
        return new ValueTask<int>(result);
    }
}

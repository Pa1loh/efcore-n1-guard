namespace N1Guard;

/// <summary>
/// Scoped — uma instância por request HTTP ou por CreateScope() em Workers.
/// Acumula o número de comandos SQL executados no escopo atual.
/// </summary>
public sealed class ContadorDeQueriesPorEscopo
{
    private int _total;

    public int Incrementar() => Interlocked.Increment(ref _total);
    public int Total => _total;
}

namespace N1Guard;

/// <summary>
/// Lançada em Development quando o número de queries no escopo excede o limite configurado.
/// </summary>
public sealed class PerformanceThresholdException(int total, int limite)
    : Exception(
        $"N+1 detectado: {total} queries no escopo (limite = {limite}). " +
        "Use Include/AsNoTracking e verifique loops com acesso ao DbContext.");

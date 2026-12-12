using System.Collections.Generic;

namespace ResetExplode;

/// <summary>
/// Monta um objeto JSON como dicionário em vez de tipo anônimo (new { ... }).
/// Motivo: o Obfuscar apaga os nomes dos parâmetros dos tipos anônimos e o System.Text.Json
/// quebra ao serializar ("erro inesperado" no login e nos relatórios). Mesmas chaves, mesmo JSON.
/// </summary>
internal static class JsonCampos
{
    public static Dictionary<string, object?> De(params (string Nome, object? Valor)[] campos)
    {
        var d = new Dictionary<string, object?>();
        foreach (var (nome, valor) in campos) d[nome] = valor;
        return d;
    }
}

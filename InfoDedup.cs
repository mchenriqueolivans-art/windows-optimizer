namespace ResetExplode;

/// <summary>
/// Meu PC (pedido do dono, 11 Dez 2026): o topo (Sistema, Hardware detalhado) tem prioridade; a lista de baixo não repete
/// o que já está lá. Só muda o que aparece na tela: o relatório exportado continua com tudo.
/// </summary>
public static class InfoDedup
{
    private static readonly Dictionary<string, string[]> ShownOnTop = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Sistema operacional"] = new[] { "Nome", "Versão", "Build", "Arquitetura", "Nome do computador" },
        ["Placa-mãe"] = new[] { "Fabricante", "Modelo" },
        ["Processador"] = new[] { "Núcleos físicos", "Threads (lógicos)" },
        ["Memória RAM"] = new[] { "Total instalado" },
        ["Resumo"] = new[] { "Em uso (no momento da leitura)" },
    };

    /// <summary>Categorias que já têm seção própria mais abaixo (Placa de vídeo) ou no topo.</summary>
    private static readonly string[] OwnSection = { "Placa de vídeo" };

    public static List<InfoNode> ForDisplay(IEnumerable<InfoNode> categories) =>
        categories.Where(c => !OwnSection.Contains(c.Header, StringComparer.OrdinalIgnoreCase))
                  .Select(c => Trim(c, c.Header))
                  .Where(c => c is not null && c.IsGroup)
                  .Select(c => c!)
                  .ToList();

    private static InfoNode? Trim(InfoNode node, string category)
    {
        if (!node.IsGroup) return node;
        var copy = new InfoNode { Header = node.Header, Value = node.Value };
        ShownOnTop.TryGetValue(node.Header, out var drop);
        // Grupo de 1º nível do Processador é o próprio CPU (o nome vira o título): usa as regras da categoria.
        if (drop is null && category == "Processador") ShownOnTop.TryGetValue(category, out drop);
        foreach (var child in node.Children)
        {
            if (!child.IsGroup && drop is not null && drop.Contains(child.Header, StringComparer.OrdinalIgnoreCase)) continue;
            var kept = Trim(child, category);
            if (kept is not null && (!child.IsGroup || kept.IsGroup)) copy.Children.Add(kept);
        }
        return copy;
    }
}

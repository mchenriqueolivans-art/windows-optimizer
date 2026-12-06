using ResetExplode;

/// <summary>In-memory stand-in for Windows state. Nothing here touches the real machine.</summary>
sealed class FakeSystemState : ISystemStateAccessor
{
    private readonly Dictionary<string, ChangeValue> _values = new(StringComparer.Ordinal);

    // No Windows real, HKEY_CURRENT_USER e HKEY_USERS\<SID> são o mesmo lugar.
    private static string Slot(ChangeTarget target) => target.ForUser(RestoreTestData.UserSid).Key;

    public List<string> Writes { get; } = new();
    public HashSet<string> FailWritesFor { get; } = new(StringComparer.Ordinal);
    public HashSet<string> FailReadsFor { get; } = new(StringComparer.Ordinal);
    public HashSet<string> IgnoreWritesFor { get; } = new(StringComparer.Ordinal);
    public Action<ChangeTarget>? BeforeWrite { get; set; }

    public ChangeValue this[ChangeTarget target]
    {
        get => _values.TryGetValue(Slot(target), out var value) ? value : ChangeValue.Missing;
        set
        {
            if (value.Exists) _values[Slot(target)] = value;
            else _values.Remove(Slot(target));
        }
    }

    public ChangeValue Read(ChangeTarget target)
    {
        if (FailReadsFor.Contains(target.Key)) throw new InvalidOperationException("leitura simulada falhou");
        return this[target];
    }

    public void Write(ChangeTarget target, ChangeValue value)
    {
        BeforeWrite?.Invoke(target);
        if (FailWritesFor.Contains(target.Key)) throw new UnauthorizedAccessException("escrita simulada negada");
        Writes.Add(target.Key);
        if (IgnoreWritesFor.Contains(target.Key)) return;
        this[target] = value;
    }
}

static class RestoreTestData
{
    public const string UserSid = "S-1-5-21-1111-2222-3333-1001";
    public static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-11-23T12:00:00Z");

    public static ChangeTarget Reg(string name, string path = @"Software\BlackHoleTests") =>
        new(ChangeKind.RegistryValue, @"HKEY_USERS\" + UserSid + @"\" + path, name);

    public static ChangeValue Dword(int value) => ChangeValue.Of(value.ToString(), ChangeDataKinds.DWord);

    public static ChangeEntry Applied(string id, ChangeTarget target, ChangeValue before, ChangeValue applied, int minute = 0) =>
        new(id, "Ajuste " + id, target, before, applied, T0.AddMinutes(minute), ChangeStatus.Applied);
}

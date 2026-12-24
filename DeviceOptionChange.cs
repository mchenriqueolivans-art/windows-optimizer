namespace ResetExplode;

internal static class DeviceOptionChange
{
    public const string Action = "diagnostico.opcao";

    public static bool IsPlanOption(ChangeTarget t, string key)
    {
        if (t.Kind != ChangeKind.PowerSetting || t.Name != "AC") return false;
        var parts = t.Location.Split('\\');
        var (group, setting) = CatalogTargets.PowerSettings[key];
        return parts.Length == 3 && Guid.TryParseExact(parts[0], "D", out _) &&
            parts[1].Equals(group, StringComparison.OrdinalIgnoreCase) &&
            parts[2].Equals(setting, StringComparison.OrdinalIgnoreCase);
    }

    public static void Toggle(ChangeTarget target, ChangeValue expected, string title, ChangeRecorder recorder,
        ISystemStateAccessor accessor, IEnumerable<ChangeEntry> history, Func<bool> stillSupported)
    {
        bool wifi = IsPlanOption(target, "wifi");
        if (recorder == ChangeRecorder.Disabled || (!wifi && !IsPlanOption(target, "usb-seletiva") && !CatalogTargets.ValidOption(target)) ||
            !expected.Exists || expected.DataKind != null || !(expected.Data is "0" or "1" || wifi && expected.Data is "2" or "3"))
            throw new InvalidOperationException("Opção indisponível ou estado desconhecido.");

        void Validate()
        {
            if (!stillSupported() || accessor.Read(target) != expected)
                throw new InvalidOperationException("O estado mudou. Confira novamente.");
        }

        Validate();
        var desired = ChangeValue.Of(expected.Data == "0" ? "1" : "0");
        if (wifi && expected.Data == "0" && history.LastOrDefault(e => e.Target == target) is
            { ActionId: Action, Status: ChangeStatus.Applied, Before: { Exists: true, Data: "2" or "3", DataKind: null } original })
            desired = original;

        recorder.Run([new PlannedChange(Action, title, target)], () =>
        {
            Validate();
            accessor.Write(target, desired);
            if (accessor.Read(target) != desired)
                throw new InvalidOperationException("O Windows não confirmou a opção.");
        }, accessor);
    }
}

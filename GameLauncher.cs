using Microsoft.Win32;

namespace ResetExplode;

/// <summary>
/// Onde o Modo de Jogo guarda e devolve as preferências temporárias de um jogo (GPU, tela cheia) no registro do usuário.
/// </summary>
public static class GameLauncher
{
    public static IGamePreferenceStore CreatePreferenceStore() => new RegistryGamePreferenceStore();

    private sealed class RegistryGamePreferenceStore : IGamePreferenceStore
    {
        public GamePreferenceRegistryValue Read(string keyPath, string executablePath)
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
            if (key is null || !key.GetValueNames().Contains(executablePath, StringComparer.OrdinalIgnoreCase))
                return GamePreferenceRegistryValue.Missing;

            var kind = key.GetValueKind(executablePath);
            if (kind is not (RegistryValueKind.String or RegistryValueKind.ExpandString) || key.GetValue(executablePath) is not string value)
                throw new InvalidOperationException($"A preferência {keyPath}\\{executablePath} não é texto; ela não será alterada sem um backup compatível.");
            return new GamePreferenceRegistryValue(true, value, (int)kind);
        }

        public void Write(string keyPath, string executablePath, GamePreferenceRegistryValue value)
        {
            if (!value.Exists)
            {
                using var existing = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
                existing?.DeleteValue(executablePath, throwOnMissingValue: false);
                return;
            }

            if (value.Value is null || value.Kind is not ((int)RegistryValueKind.String) and not ((int)RegistryValueKind.ExpandString))
                throw new InvalidOperationException("O backup da preferência do jogo está inválido.");
            using var key = Registry.CurrentUser.CreateSubKey(keyPath);
            key.SetValue(executablePath, value.Value, (RegistryValueKind)value.Kind);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Interface.Textures.TextureWraps;

namespace CharacterProfileSwitch;

/// <summary>
/// Acceso por reflexión al ProfileManager de Dalamud (IsBusy) y a PluginManager para aplicar plugins de forma exclusiva.
/// </summary>
public class ProfileManagerBridge
{
    private readonly IPluginLog _log;
    private readonly IDalamudPluginInterface _pluginInterface;
    private object? _profileManager;
    private Type? _profileManagerType;
    private PropertyInfo? _getIsBusy;
    private bool _resolved;

    // Iconos de plugins vía PluginImageCache (internal) por reflexión
    private bool _iconCacheResolved;
    private object? _pluginImageCache;
    private object? _pluginManager;
    private PropertyInfo? _installedPluginsProperty;
    private PropertyInfo? _defaultIconProperty;
    private MethodInfo? _tryGetIconMethod;
    // Para ApplyPluginsExclusiveAsync: métodos LoadAsync/UnloadAsync en LocalPlugin
    private MethodInfo? _loadAsyncMethod;
    private MethodInfo? _unloadAsyncMethod;

    public ProfileManagerBridge(IDalamudPluginInterface pluginInterface, IPluginLog log)
    {
        _pluginInterface = pluginInterface;
        _log = log;
    }

    /// <summary>
    /// Resuelve el ProfileManager y los miembros por reflexión (una sola vez).
    /// </summary>
    private bool EnsureResolved()
    {
        if (_resolved)
            return _profileManager != null;

        _resolved = true;
        try
        {
            var assembly = typeof(IDalamudPluginInterface).Assembly;
            _profileManagerType = assembly.GetType("Dalamud.Plugin.Internal.Profiles.ProfileManager");
            if (_profileManagerType == null)
            {
                _log.Warning("[CPS] No se encontró ProfileManager en el ensamblado de Dalamud.");
                return false;
            }

            _profileManager = _pluginInterface.GetService(_profileManagerType);
            if (_profileManager == null)
            {
                _log.Warning("[CPS] No se pudo obtener la instancia de ProfileManager.");
                return false;
            }

            _getIsBusy = _profileManagerType.GetProperty("IsBusy", BindingFlags.Public | BindingFlags.Instance);
            if (_getIsBusy == null)
            {
                _log.Warning("[CPS] No se encontró IsBusy en ProfileManager.");
                return false;
            }

            _log.Debug("[CPS] ProfileManager resuelto por reflexión correctamente.");
            return true;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "[CPS] Error al resolver ProfileManager por reflexión.");
            return false;
        }
    }

    /// <summary>
    /// Indica si el gestor está ocupado (aplicando cambios).
    /// </summary>
    public bool IsBusy
    {
        get
        {
            if (!EnsureResolved() || _profileManager == null || _getIsBusy == null)
                return false;
            try
            {
                return (bool)(_getIsBusy!.GetValue(_profileManager) ?? false);
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Aplica solo los plugins indicados (InternalName) de forma exclusiva.
    /// Prepara 4 listas: (1) plugins a tener habilitados, (2) plugins actualmente activos, (3) a deshabilitar, (4) a habilitar.
    /// Ejecuta primero deshabilitar lista 3, luego habilitar lista 4. Nunca descarga CPS.
    /// </summary>
    public async Task<bool> ApplyPluginsExclusiveAsync(IReadOnlyList<string> pluginInternalNames)
    {
        if (pluginInternalNames == null || pluginInternalNames.Count == 0)
            return false;
        if (!EnsureIconCacheResolved() || _pluginManager == null || _installedPluginsProperty == null || _loadAsyncMethod == null || _unloadAsyncMethod == null)
        {
            _log.Warning("[CPS] No se puede aplicar plugins exclusivos: PluginManager o métodos Load/Unload no disponibles.");
            return false;
        }

        var selfName = _pluginInterface.InternalName ?? string.Empty;

        try
        {
            var installedEnumerable = _installedPluginsProperty.GetValue(_pluginManager) as System.Collections.IEnumerable;
            if (installedEnumerable == null)
            {
                _log.Warning("[CPS] No se pudo obtener la lista de plugins instalados.");
                return false;
            }

            var installedList = installedEnumerable.Cast<object>().Where(p => p != null).ToList();

            // Lista 1: Todos los plugins que deben quedar habilitados (perfiles activados)
            var list1WantEnabled = new HashSet<string>(pluginInternalNames.Where(n => !string.IsNullOrEmpty(n)), StringComparer.OrdinalIgnoreCase);
            list1WantEnabled.Add(selfName); // CPS siempre debe quedar cargado

            // Lista 2: Todos los plugins que actualmente están activos en Dalamud (InternalName + objeto), sin repetir por InternalName
            var list2CurrentlyLoaded = new List<(string InternalName, object Plugin)>();
            var seenList2 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var plugin in installedList)
            {
                var (name, isLoaded) = GetPluginInternalNameAndLoaded(plugin);
                if (string.IsNullOrEmpty(name) || !isLoaded) continue;
                if (!seenList2.Add(name)) continue; // ya añadido este InternalName
                list2CurrentlyLoaded.Add((name, plugin));
            }

            // Lista 3: De la lista 2, los que NO están en la lista 1 → plugins a deshabilitar (excluir CPS), sin repetir referencias
            var list3ToDisable = list2CurrentlyLoaded
                .Where(x => !list1WantEnabled.Contains(x.InternalName) && !string.Equals(x.InternalName, selfName, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.Plugin)
                .Distinct()
                .ToList();

            // Lista 4: Plugins que faltan por habilitar (están en lista 1 pero no cargados y son aplicables), sin repetir por InternalName
            var list4ToEnable = new List<object>();
            var seenList4 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var plugin in installedList)
            {
                var (name, isLoaded) = GetPluginInternalNameAndLoaded(plugin);
                if (string.IsNullOrEmpty(name) || string.Equals(name, selfName, StringComparison.OrdinalIgnoreCase)) continue;
                if (!list1WantEnabled.Contains(name) || isLoaded) continue;
                if (!GetPluginApplicableForLoad(plugin)) continue;
                if (!seenList4.Add(name)) continue; // ya añadido este InternalName
                list4ToEnable.Add(plugin);
            }

            _log.Debug("[CPS] Lista 1 (habilitados deseados): {Count}. Lista 2 (activos): {Loaded}. Lista 3 (a deshabilitar): {Disable}. Lista 4 (a habilitar): {Enable}.",
                list1WantEnabled.Count, list2CurrentlyLoaded.Count, list3ToDisable.Count, list4ToEnable.Count);

            // Ejecutar: primero deshabilitar lista 3, luego habilitar lista 4
            var unloadArg = GetUnloadAsyncEnumArg();

            if (list3ToDisable.Count > 0)
            {
                var disableTasks = list3ToDisable.Select(plugin => InvokeUnloadAsync(plugin, unloadArg)).Where(t => t != null).Cast<Task>().ToList();
                await Task.WhenAll(disableTasks).ConfigureAwait(false);
                _log.Debug("[CPS] Deshabilitados {Count} plugins.", list3ToDisable.Count);
            }

            if (list4ToEnable.Count > 0)
            {
                var enableTasks = list4ToEnable.Select(plugin => _loadAsyncMethod.Invoke(plugin, new object[] { PluginLoadReason.Installer, false }) as Task).Where(t => t != null).Cast<Task>().ToList();
                await Task.WhenAll(enableTasks).ConfigureAwait(false);
                _log.Debug("[CPS] Habilitados {Count} plugins.", list4ToEnable.Count);
            }

            await SyncDefaultProfileWantStateAsync(list1WantEnabled, installedList).ConfigureAwait(false);

            _log.Info("[CPS] Plugins exclusivos aplicados: {Plugins}", string.Join(", ", pluginInternalNames));
            return true;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "[CPS] Error al aplicar plugins exclusivos.");
            return false;
        }
    }

    /// <summary>
    /// Sincroniza el "want" del perfil por defecto de Dalamud con la lista aplicada, para que el Instalador de plugins
    /// muestre correctamente activado/desactivado (usa IsWantedByAnyProfile, no solo IsLoaded).
    /// </summary>
    private async Task SyncDefaultProfileWantStateAsync(HashSet<string> wantEnabledSet, List<object> installedList)
    {
        if (!EnsureResolved() || _profileManager == null || _profileManagerType == null) return;
        try
        {
            var defaultProfileProp = _profileManagerType.GetProperty("DefaultProfile", BindingFlags.Public | BindingFlags.Instance);
            var defaultProfile = defaultProfileProp?.GetValue(_profileManager);
            if (defaultProfile == null) return;

            var addOrUpdateMethod = defaultProfile.GetType().GetMethod("AddOrUpdateAsync", BindingFlags.Public | BindingFlags.Instance, null,
                new[] { typeof(Guid), typeof(string), typeof(bool), typeof(bool) }, null);
            if (addOrUpdateMethod == null) return;

            var selfName = _pluginInterface.InternalName ?? string.Empty;
            foreach (var plugin in installedList)
            {
                var (internalName, _) = GetPluginInternalNameAndLoaded(plugin);
                if (string.IsNullOrEmpty(internalName)) continue;
                if (string.Equals(internalName, selfName, StringComparison.OrdinalIgnoreCase)) continue; // CPS no debe tocar su propio estado; solo el instalador de Dalamud lo activa/desactiva
                var workingId = GetEffectiveWorkingPluginId(plugin);
                if (workingId == Guid.Empty) continue;
                var want = wantEnabledSet.Contains(internalName);
                var task = addOrUpdateMethod.Invoke(defaultProfile, new object[] { workingId, internalName, want, false }) as Task;
                if (task != null)
                    await task.ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "[CPS] No se pudo sincronizar el perfil por defecto de Dalamud (el listado puede seguir mostrando estado antiguo).");
        }
    }

    private static Guid GetEffectiveWorkingPluginId(object plugin)
    {
        var type = plugin.GetType();
        var prop = type.GetProperty("EffectiveWorkingPluginId", BindingFlags.Public | BindingFlags.Instance);
        if (prop?.GetValue(plugin) is Guid g) return g;
        return Guid.Empty;
    }

    private (string? InternalName, bool IsLoaded) GetPluginInternalNameAndLoaded(object plugin)
    {
        var type = plugin.GetType();
        var inProp = type.GetProperty("InternalName", BindingFlags.Public | BindingFlags.Instance);
        var name = inProp?.GetValue(plugin) as string;
        var isLoadedProp = type.GetProperty("IsLoaded", BindingFlags.Public | BindingFlags.Instance);
        var isLoaded = (bool)(isLoadedProp?.GetValue(plugin) ?? false);
        return (name, isLoaded);
    }

    private bool GetPluginApplicableForLoad(object plugin)
    {
        var type = plugin.GetType();
        var prop = type.GetProperty("ApplicableForLoad", BindingFlags.Public | BindingFlags.Instance);
        return (bool)(prop?.GetValue(plugin) ?? false);
    }

    private object? GetUnloadAsyncEnumArg()
    {
        var unloadParams = _unloadAsyncMethod?.GetParameters();
        if (unloadParams == null || unloadParams.Length != 1) return null;
        return Enum.ToObject(unloadParams[0].ParameterType, 1); // WaitBeforeDispose
    }

    private Task? InvokeUnloadAsync(object plugin, object? unloadArg)
    {
        if (_unloadAsyncMethod == null) return null;
        var task = (unloadArg == null ? _unloadAsyncMethod.Invoke(plugin, null) : _unloadAsyncMethod.Invoke(plugin, new[] { unloadArg })) as Task;
        return task;
    }

    /// <summary>
    /// Obtiene los plugins instalados (InternalName, Name para mostrar) usando la API pública de Dalamud.
    /// </summary>
    public IReadOnlyList<(string InternalName, string DisplayName)> GetInstalledPlugins()
    {
        try
        {
            var list = _pluginInterface.InstalledPlugins;
            if (list == null) return Array.Empty<(string, string)>();
            var result = new List<(string, string)>();
            foreach (var p in list)
            {
                if (p == null || string.IsNullOrEmpty(p.InternalName)) continue;
                result.Add((p.InternalName, p.Name ?? p.InternalName));
            }
            return result;
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "[CPS] No se pudo listar plugins instalados.");
            return Array.Empty<(string, string)>();
        }
    }

    /// <summary>
    /// Resuelve PluginImageCache y PluginManager por reflexión para obtener iconos (una sola vez).
    /// </summary>
    private bool EnsureIconCacheResolved()
    {
        if (_iconCacheResolved)
            return _pluginImageCache != null && _pluginManager != null;

        _iconCacheResolved = true;
        try
        {
            var assembly = typeof(IDalamudPluginInterface).Assembly;
            var picType = assembly.GetType("Dalamud.Interface.Internal.Windows.PluginImageCache");
            var pmType = assembly.GetType("Dalamud.Plugin.Internal.PluginManager");
            if (picType == null || pmType == null)
            {
                _log.Debug("[CPS] PluginImageCache o PluginManager no encontrados en el ensamblado.");
                return false;
            }

            _pluginImageCache = _pluginInterface.GetService(picType);
            _pluginManager = _pluginInterface.GetService(pmType);
            if (_pluginImageCache == null || _pluginManager == null)
            {
                _log.Debug("[CPS] No se pudo obtener PluginImageCache o PluginManager.");
                return false;
            }

            _installedPluginsProperty = pmType.GetProperty("InstalledPlugins", BindingFlags.Public | BindingFlags.Instance);
            _defaultIconProperty = picType.GetProperty("DefaultIcon", BindingFlags.Public | BindingFlags.Instance);
            var methods = picType.GetMethods(BindingFlags.Public | BindingFlags.Instance);
            foreach (var m in methods)
            {
                if (m.Name != "TryGetIcon") continue;
                var ps = m.GetParameters();
                if (ps.Length == 5 && ps[3].ParameterType.IsByRef && ps[4].ParameterType.IsByRef)
                {
                    _tryGetIconMethod = m;
                    break;
                }
            }

            if (_installedPluginsProperty == null || _defaultIconProperty == null || _tryGetIconMethod == null)
            {
                _log.Debug("[CPS] Faltan propiedades o método en PluginImageCache/PluginManager.");
                return false;
            }

            // Resolver LoadAsync/UnloadAsync de LocalPlugin para activación exclusiva de plugins
            var localPluginType = assembly.GetType("Dalamud.Plugin.Internal.Types.LocalPlugin");
            if (localPluginType != null)
            {
                _loadAsyncMethod = localPluginType.GetMethod("LoadAsync", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(PluginLoadReason), typeof(bool) }, null);
                var unloadMethods = localPluginType.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == "UnloadAsync").ToList();
                _unloadAsyncMethod = unloadMethods.FirstOrDefault(m => m.GetParameters().Length <= 1);
            }

            _log.Debug("[CPS] PluginImageCache resuelto por reflexión correctamente.");
            return true;
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "[CPS] Error al resolver PluginImageCache por reflexión.");
            return false;
        }
    }

    /// <summary>
    /// Obtiene la textura del icono de un plugin por InternalName (como en Colecciones de Dalamud).
    /// Usa PluginImageCache.TryGetIcon por reflexión; si no hay icono devuelve DefaultIcon.
    /// </summary>
    public IDalamudTextureWrap? GetPluginIcon(string internalName)
    {
        if (string.IsNullOrEmpty(internalName) || !EnsureIconCacheResolved() || _pluginImageCache == null || _pluginManager == null)
            return null;

        try
        {
            var installedEnumerable = _installedPluginsProperty!.GetValue(_pluginManager) as System.Collections.IEnumerable;
            if (installedEnumerable == null) return null;

            object? localPlugin = null;
            object? manifest = null;
            bool isThirdParty = false;
            foreach (var item in installedEnumerable.Cast<object>())
            {
                if (item == null) continue;
                var inProp = item.GetType().GetProperty("InternalName", BindingFlags.Public | BindingFlags.Instance);
                var name = inProp?.GetValue(item) as string;
                if (!string.Equals(name, internalName, StringComparison.OrdinalIgnoreCase)) continue;
                localPlugin = item;
                var manifestProp = item.GetType().GetProperty("Manifest", BindingFlags.Public | BindingFlags.Instance);
                manifest = manifestProp?.GetValue(item);
                var thirdProp = item.GetType().GetProperty("IsThirdParty", BindingFlags.Public | BindingFlags.Instance);
                isThirdParty = (bool)(thirdProp?.GetValue(item) ?? false);
                break;
            }

            if (manifest == null) return GetDefaultIcon();

            var args = new object?[] { localPlugin, manifest, isThirdParty, null, null };
            var ok = (bool)(_tryGetIconMethod!.Invoke(_pluginImageCache, args) ?? false);
            var icon = args[3] as IDalamudTextureWrap;
            return icon ?? GetDefaultIcon();
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "[CPS] Error al obtener icono del plugin {Name}.", internalName);
            return GetDefaultIcon();
        }
    }

    private IDalamudTextureWrap? GetDefaultIcon()
    {
        if (_pluginImageCache == null || _defaultIconProperty == null) return null;
        try
        {
            return _defaultIconProperty.GetValue(_pluginImageCache) as IDalamudTextureWrap;
        }
        catch
        {
            return null;
        }
    }
}

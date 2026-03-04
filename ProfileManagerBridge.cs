using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Interface.Textures.TextureWraps;

namespace CharacterProfileSwitch;

public class ProfileManagerBridge
{
    private readonly IPluginLog _log;
    private object? _profileManager;
    private Type? _profileManagerType;
    private PropertyInfo? _getIsBusy;
    private bool _resolved;

    private bool _iconCacheResolved;
    private object? _pluginImageCache;
    private object? _pluginManager;
    private PropertyInfo? _installedPluginsProperty;
    private PropertyInfo? _defaultIconProperty;
    private MethodInfo? _tryGetIconMethod;
    private MethodInfo? _loadAsyncMethod;
    private MethodInfo? _unloadAsyncMethod;

    public ProfileManagerBridge(IPluginLog log)
    {
        _log = log;
    }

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
                _log.Warning("No se encontró ProfileManager en el ensamblado de Dalamud.");
                return false;
            }

            _profileManager = Plugin.PluginInterface.GetService(_profileManagerType);
            if (_profileManager == null)
            {
                _log.Warning("No se pudo obtener la instancia de ProfileManager.");
                return false;
            }

            _getIsBusy = _profileManagerType.GetProperty("IsBusy", BindingFlags.Public | BindingFlags.Instance);
            if (_getIsBusy == null)
            {
                _log.Warning("No se encontró IsBusy en ProfileManager.");
                return false;
            }

            _log.Debug("ProfileManager resuelto por reflexión correctamente.");
            return true;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Error al resolver ProfileManager por reflexión.");
            return false;
        }
    }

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

    public async Task<bool> ApplyPluginsExclusiveAsync(IReadOnlyList<string> pluginInternalNames)
    {
        if (pluginInternalNames == null)
            return false;
        if (!EnsureIconCacheResolved() || _pluginManager == null || _installedPluginsProperty == null || _loadAsyncMethod == null || _unloadAsyncMethod == null)
        {
            _log.Warning("No se puede aplicar plugins exclusivos: PluginManager o métodos Load/Unload no disponibles.");
            return false;
        }

        var selfName = Plugin.PluginInterface.InternalName ?? string.Empty;

        try
        {
            var installedEnumerable = _installedPluginsProperty.GetValue(_pluginManager) as System.Collections.IEnumerable;
            if (installedEnumerable == null)
            {
                _log.Warning("No se pudo obtener la lista de plugins instalados.");
                return false;
            }

            var installedList = installedEnumerable.Cast<object>().Where(p => p != null).ToList();

            var list1WantEnabled = new HashSet<string>(pluginInternalNames.Where(n => !string.IsNullOrEmpty(n)), StringComparer.OrdinalIgnoreCase);
            
            var missingPlugins = list1WantEnabled.Where(n => !installedList.Any(p => 
            {
                var (iname, _) = GetPluginInternalNameAndLoaded(p);
                return string.Equals(iname, n, StringComparison.OrdinalIgnoreCase);
            })).ToList();

            if (missingPlugins.Count > 0)
            {
                _log.Warning("Se intentaron aplicar plugins que no están instalados: {0}", string.Join(", ", missingPlugins));
            }

            list1WantEnabled.Add(selfName);

            var list2CurrentlyLoaded = new List<(string InternalName, object Plugin)>();
            var seenList2 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var plugin in installedList)
            {
                var (name, isLoaded) = GetPluginInternalNameAndLoaded(plugin);
                if (string.IsNullOrEmpty(name) || !isLoaded) continue;
                if (!seenList2.Add(name)) continue;
                list2CurrentlyLoaded.Add((name, plugin));
            }

            var list3ToDisable = list2CurrentlyLoaded
                .Where(x => !list1WantEnabled.Contains(x.InternalName) && !string.Equals(x.InternalName, selfName, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.Plugin)
                .Distinct()
                .ToList();

            var list4ToEnable = new List<object>();
            var seenList4 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var plugin in installedList)
            {
                var (name, isLoaded) = GetPluginInternalNameAndLoaded(plugin);
                if (string.IsNullOrEmpty(name) || string.Equals(name, selfName, StringComparison.OrdinalIgnoreCase)) continue;
                if (!list1WantEnabled.Contains(name) || isLoaded) continue;
                if (!GetPluginApplicableForLoad(plugin)) continue;
                if (!seenList4.Add(name)) continue;
                list4ToEnable.Add(plugin);
            }

            _log.Debug("Lista 1 (habilitados deseados): {Count}. Lista 2 (activos): {Loaded}. Lista 3 (a deshabilitar): {Disable}. Lista 4 (a habilitar): {Enable}.",
                list1WantEnabled.Count, list2CurrentlyLoaded.Count, list3ToDisable.Count, list4ToEnable.Count);

            var unloadArg = GetUnloadAsyncEnumArg();

            if (list3ToDisable.Count > 0)
            {
                var disableTasks = list3ToDisable.Select(plugin => SafeUnloadAsync(plugin, unloadArg)).ToList();
                await Task.WhenAll(disableTasks).ConfigureAwait(false);
                _log.Debug("Deshabilitados {Count} plugins.", list3ToDisable.Count);
            }

            if (list4ToEnable.Count > 0)
            {
                var enableTasks = list4ToEnable.Select(plugin => _loadAsyncMethod.Invoke(plugin, new object[] { PluginLoadReason.Installer, false }) as Task).Where(t => t != null).Cast<Task>().ToList();
                await Task.WhenAll(enableTasks).ConfigureAwait(false);
                _log.Debug("Habilitados {Count} plugins.", list4ToEnable.Count);
            }

            await SyncDefaultProfileWantStateAsync(list1WantEnabled, installedList).ConfigureAwait(false);

            _log.Info("Plugins exclusivos aplicados: {Plugins}", string.Join(", ", pluginInternalNames));
            return true;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Error al aplicar plugins exclusivos.");
            return false;
        }
    }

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

            var selfName = Plugin.PluginInterface.InternalName ?? string.Empty;
            foreach (var plugin in installedList)
            {
                var (internalName, _) = GetPluginInternalNameAndLoaded(plugin);
                if (string.IsNullOrEmpty(internalName)) continue;
                if (string.Equals(internalName, selfName, StringComparison.OrdinalIgnoreCase)) continue;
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
            _log.Debug(ex, "No se pudo sincronizar el perfil por defecto de Dalamud (el listado puede seguir mostrando estado antiguo).");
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

    private bool GetPluginIsDev(object plugin)
    {
        var type = plugin.GetType();
        var prop = type.GetProperty("IsDev", BindingFlags.Public | BindingFlags.Instance);
        return (bool)(prop?.GetValue(plugin) ?? false);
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
        return Enum.ToObject(unloadParams[0].ParameterType, 1);
    }

    private Task? InvokeUnloadAsync(object plugin, object? unloadArg)
    {
        if (_unloadAsyncMethod == null) return null;
        var task = (unloadArg == null ? _unloadAsyncMethod.Invoke(plugin, null) : _unloadAsyncMethod.Invoke(plugin, new[] { unloadArg })) as Task;
        return task;
    }

    private async Task SafeUnloadAsync(object plugin, object? unloadArg)
    {
        var task = InvokeUnloadAsync(plugin, unloadArg);
        if (task == null) return;

        try
        {
            await task.ConfigureAwait(false);
        }
        catch (AggregateException)
        {
        }
        catch (Exception ex)
        {
            var (name, _) = GetPluginInternalNameAndLoaded(plugin);
            _log.Warning(ex, "Error inesperado al descargar plugin {PluginName}", name ?? "desconocido");
        }
    }

    public IReadOnlyList<(string InternalName, string DisplayName, bool IsDev)> GetInstalledPlugins()
    {
        try
        {
            var list = Plugin.PluginInterface.InstalledPlugins;
            if (list == null) return Array.Empty<(string, string, bool)>();
            var result = new List<(string, string, bool)>();
            foreach (var p in list)
            {
                if (p == null || string.IsNullOrEmpty(p.InternalName)) continue;
                bool isDev = GetPluginIsDev(p);
                result.Add((p.InternalName, p.Name ?? p.InternalName, isDev));
            }
            return result;
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "No se pudo listar plugins instalados.");
            return Array.Empty<(string, string, bool)>();
        }
    }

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
                _log.Debug("PluginImageCache o PluginManager no encontrados en el ensamblado.");
                return false;
            }

            _pluginImageCache = Plugin.PluginInterface.GetService(picType);
            _pluginManager = Plugin.PluginInterface.GetService(pmType);
            if (_pluginImageCache == null || _pluginManager == null)
            {
                _log.Debug("No se pudo obtener PluginImageCache o PluginManager.");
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
                _log.Debug("Faltan propiedades o método en PluginImageCache/PluginManager.");
                return false;
            }

            var localPluginType = assembly.GetType("Dalamud.Plugin.Internal.Types.LocalPlugin");
            if (localPluginType != null)
            {
                _loadAsyncMethod = localPluginType.GetMethod("LoadAsync", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(PluginLoadReason), typeof(bool) }, null);
                var unloadMethods = localPluginType.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == "UnloadAsync").ToList();
                _unloadAsyncMethod = unloadMethods.FirstOrDefault(m => m.GetParameters().Length <= 1);
            }

            _log.Debug("PluginImageCache resuelto por reflexión correctamente.");
            return true;
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "Error al resolver PluginImageCache por reflexión.");
            return false;
        }
    }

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
            _log.Debug(ex, "Error al obtener icono del plugin {Name}.", internalName);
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

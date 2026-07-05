using OSC.Hub.Abstractions.Modules;

namespace OSC.Hub.Host.Modules;

public sealed class ModuleServiceRegistry : IModuleServiceRegistry
{
    private readonly Dictionary<Type, object> _services = new();

    public void RegisterSingleton<T>(T instance) where T : class =>
        RegisterSingleton(typeof(T), instance);

    public void RegisterSingleton(Type serviceType, object instance) =>
        _services[serviceType] = instance;

    public T? GetService<T>() where T : class =>
        _services.TryGetValue(typeof(T), out var value) ? (T)value : null;

    public bool TryGetService<T>(out T? service) where T : class
    {
        if (_services.TryGetValue(typeof(T), out var value))
        {
            service = (T)value;
            return true;
        }

        service = null;
        return false;
    }

    public void Clear() => _services.Clear();
}

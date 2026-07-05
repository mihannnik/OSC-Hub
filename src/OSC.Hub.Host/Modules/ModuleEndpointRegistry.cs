using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;
using OSC.Hub.Abstractions.Modules;

namespace OSC.Hub.Host.Modules;

public sealed class ModuleEndpointRegistry : IModuleEndpointRegistry
{
    private readonly ConcurrentDictionary<string, List<ModuleRouteRegistration>> _routes = new(StringComparer.OrdinalIgnoreCase);

    public void Register(string moduleId, ModuleRouteRegistration route)
    {
        var list = _routes.GetOrAdd(moduleId, _ => []);
        lock (list)
        {
            list.Add(route);
        }
    }

    public void ClearModule(string moduleId)
    {
        _routes.TryRemove(moduleId, out _);
    }

    public bool TryGetHandler(string moduleId, string method, string path, HttpContext context, out Func<HttpContext, Task<ModuleResponse>>? handler)
    {
        handler = null;
        if (!_routes.TryGetValue(moduleId, out var list))
            return false;

        lock (list)
        {
            var exact = list.FirstOrDefault(r =>
                r.Method.Equals(method, StringComparison.OrdinalIgnoreCase) &&
                r.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
            {
                handler = exact.Handler;
                return true;
            }

            foreach (var route in list)
            {
                if (!route.Method.Equals(method, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (RouteMatcher.TryMatch(route.Path, path, out var values))
                {
                    context.Items["moduleRouteValues"] = values;
                    handler = route.Handler;
                    return true;
                }
            }
        }

        return false;
    }
}

internal static class RouteMatcher
{
    public static bool TryMatch(string template, string path, out Dictionary<string, string> values)
    {
        values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var templateParts = template.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var pathParts = path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (templateParts.Length != pathParts.Length)
            return false;

        for (var i = 0; i < templateParts.Length; i++)
        {
            var segment = templateParts[i];
            var value = pathParts[i];
            if (segment.StartsWith('{') && segment.EndsWith('}'))
            {
                var inner = segment[1..^1];
                var name = inner;
                var constraint = string.Empty;
                var colon = inner.IndexOf(':');
                if (colon >= 0)
                {
                    name = inner[..colon];
                    constraint = inner[(colon + 1)..];
                }

                if (!MatchConstraint(constraint, value))
                    return false;
                values[name] = value;
            }
            else if (!segment.Equals(value, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool MatchConstraint(string constraint, string value) => constraint switch
    {
        "" => true,
        "int" => int.TryParse(value, out _),
        "guid" => Guid.TryParse(value, out _),
        _ => true
    };
}

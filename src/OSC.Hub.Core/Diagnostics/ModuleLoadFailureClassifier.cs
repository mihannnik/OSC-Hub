using System.Reflection;

namespace OSC.Hub.Core.Diagnostics;

public static class ModuleLoadFailureClassifier
{
    private const string AbstractionsAssembly = "OSC.Hub.Abstractions";

    public static bool IsAbstractionsSdkMismatch(Exception? ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (IsAbstractionsTypeLoad(current))
                return true;

            if (current is ReflectionTypeLoadException reflection)
            {
                foreach (var loaderEx in reflection.LoaderExceptions ?? [])
                {
                    if (loaderEx is not null && IsAbstractionsSdkMismatch(loaderEx))
                        return true;
                }
            }
        }

        return false;
    }

    private static bool IsAbstractionsTypeLoad(Exception ex) =>
        ex switch
        {
            TypeLoadException tle => ReferencesAbstractions(tle.Message, tle.TypeName),
            FileNotFoundException fnf => ReferencesAbstractions(fnf.Message, fnf.FileName),
            FileLoadException fle => ReferencesAbstractions(fle.Message, fle.FileName),
            BadImageFormatException bie => ReferencesAbstractions(bie.Message, null),
            MissingMethodException mme => ReferencesAbstractions(mme.Message, null),
            MissingMemberException mme => ReferencesAbstractions(mme.Message, null),
            _ => false
        };

    private static bool ReferencesAbstractions(string? message, string? typeOrAssembly) =>
        ContainsAbstractions(message) || ContainsAbstractions(typeOrAssembly);

    private static bool ContainsAbstractions(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Contains(AbstractionsAssembly, StringComparison.OrdinalIgnoreCase);
}

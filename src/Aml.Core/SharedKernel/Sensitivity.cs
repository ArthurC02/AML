namespace Aml.Core.SharedKernel;

public enum Sensitivity { Personal, Identifier }

[AttributeUsage(AttributeTargets.Property)]
public sealed class SensitivityAttribute(Sensitivity level) : Attribute
{
    public Sensitivity Level { get; } = level;
}

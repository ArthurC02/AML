using AngleSharp.Dom;

namespace Aml.Infra.SharedKernel.Html;

public static class NestingDepth
{
    public const int Max = 256;

    internal static void Check(INode root)
    {
        var pending = new Stack<(INode Node, int Depth)>();
        pending.Push((root, 0));
        while (pending.TryPop(out var at)) PushChildElements(pending, at.Node, at.Depth);
    }

    private static void PushChildElements(Stack<(INode Node, int Depth)> pending, INode node, int depth)
    {
        if (depth > Max) throw new FormatException($"The page nests elements deeper than {Max} levels.");
        foreach (var child in node.ChildNodes) PushElement(pending, child, depth + 1);
    }

    private static void PushElement(Stack<(INode Node, int Depth)> pending, INode child, int depth)
    {
        if (child is IElement) pending.Push((child, depth));
    }
}

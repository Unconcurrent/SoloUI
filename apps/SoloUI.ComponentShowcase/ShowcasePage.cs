namespace SoloUI.ComponentShowcase;

/// <summary>One page of the showcase: what the navigation lists, and how to build the page when it is shown.</summary>
/// <param name="Name">The name listed and shown as the page's title; unique in the catalog.</param>
/// <param name="Summary">One sentence under the title saying what to try.</param>
/// <param name="Create">Builds a fresh page; the showcase disposes it when another page is shown.</param>
internal sealed record ShowcasePage(string Name, string Summary, Func<Control> Create);

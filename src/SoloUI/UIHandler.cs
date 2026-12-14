namespace SoloUI;

/// <summary>Handles a SoloUI event. Ordinary SoloUI events use this delegate.</summary>
/// <typeparam name="TArgs">The type of the event arguments.</typeparam>
/// <param name="sender">The control or object that raised the event.</param>
/// <param name="e">The event arguments, valid until the returned task completes, including across <see langword="await"/>.</param>
/// <returns>
/// A task the framework awaits before it runs the next handler or bubbles the event. A handler that finishes without
/// suspending returns <see langword="default"/> and allocates nothing.
/// </returns>
/// <remarks>
/// Handlers run in subscription order. When a handler throws, synchronously or after an <see langword="await"/>, the
/// rest of that raise is skipped and the exception goes to the application's unhandled-exception handling.
/// </remarks>
public delegate ValueTask UIHandler<in TArgs>(object sender, TArgs e);


/// <summary>Draws synchronously with a borrowed frame context.</summary>
/// <param name="sender">The control raising the paint event.</param>
/// <param name="context">The frame context, valid only during this call.</param>
/// <returns>A completed task. Returning an unfinished task aborts painting.</returns>
public delegate ValueTask UIPaintHandler(object sender, in PaintContext context);

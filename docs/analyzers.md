# Control-authoring diagnostics

The SoloUI package loads a C# analyzer for code that uses the framework. These diagnostics are errors by default.

| Diagnostic | What it checks |
| --- | --- |
| SUI1001 | Null-forgiving expressions, including `null!` and `default!`. |
| SUI1002 | Field-like events on controls. Use explicit add/remove accessors and the framework's observed event storage. |
| SUI1003 | Literal colours in a control's default foreground/background role or writes to its own appearance. Use the effective theme role. |
| SUI1004 | Control mutation, visual invalidation and layout reentry in `PaintBox.Paint` handlers and control or visual paint and measure overrides. Measuring a child during measurement is permitted. |
| SUI1005 | A statically identified paint handler can suspend while borrowing its paint context. |
| SUI1006 | An authored type needs its own immutable typed table, inherited metadata, and a parameterless factory if concrete. |
| SUI1007 | A control's instance `Design` must return its own `DesignInfo`. |
| SUI1008 | A configurable property or event needs a correctly typed design entry or an explicit code-only reason. |
| SUI1009 | Direct file access in a `PaintBox.Paint` handler. Read or write files outside the callback and paint prepared data. |

The colour check uses the drawing and control symbols. It follows non-escaping, single-definition locals to a default colour return or an assignment to the control's own appearance. It allows explicit overrides at a call site, comparison-only colours, intrinsic and content colours, and dynamic pixel decoding. Empty and transparent remain valid, including the constant named and known-colour forms of transparent.

The frame checks follow direct `PaintBox.Paint` subscriptions, named Designer bindings and visual and control override chains. Direct calls to synchronous, non-iterator local functions are checked for mutation and file access. Local geometry, ordinary collections and measuring children during measurement are allowed. Known pending return values are checked in conditional and switch branches. For constant switch inputs, checks stop where a pattern's reachability is unresolved. Direct standard file and directory operations, metadata access and path-based stream construction are checked. In-memory stream operations and path-only values are allowed.

Effective public accessibility includes every containing type. Non-public helpers participate when they declare their own table, override the design bridge, or are used through a typed authoring contract. Standalone models join through actual authored metadata, owned content or registration. Base entries cover inherited declarations. A new public property or event needs an entry on the new type. The analyzer follows direct typed entries and straight-line static builder helpers. Direct adapters use the selected owner and their supplied values or handlers. A factory produces a fresh instance. Review covers opaque helpers and deferred callbacks.

These checks operate on compiled C# symbols and operations. Review still covers opaque method calls, unresolved delegate flow, resource lifetimes, application-specific colour meaning, steady-frame allocation and indirect I/O. Generated C# can identify a hand-authored handler or type for analysis. Diagnostics are reported on authored code. A source project may reference the analyzer with `OutputItemType="Analyzer"` and `ReferenceOutputAssembly="false"`. A normal SoloUI package reference loads it automatically.

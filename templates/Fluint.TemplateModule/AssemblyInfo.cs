using Fluint.Layer.Modularity;

// The promise that this module can be replaced while Fluint runs: it stops its own threads and timers in
// Dispose, and leaves nothing behind in static events or libraries. The rules are in
// docs/articles/module-hot-swap.md. Without this line a change needs a restart.
[assembly: ModuleSwap(SwapLevel.Live)]

using Xunit;

// The tests share machine-wide resources: free TCP ports picked by bind-and-release, the process tree of the test host (the launch tests make it a
// child subreaper, which changes who adopts the fake servers' processes) and /proc scans. Running classes in parallel made them collide.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

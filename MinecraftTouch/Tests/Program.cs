using MinecraftTouch.Services;

try
{
    var count = 0;
    ModeDetectionTests.Run((success, name) =>
    {
        if (!success) throw new InvalidOperationException(name);
        count++;
        Console.WriteLine("PASS " + name);
    });
    Console.WriteLine($"PASS {count} mode detection checks. Native touch/game interaction requires Windows testing.");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine("FAIL " + ex);
    return 1;
}

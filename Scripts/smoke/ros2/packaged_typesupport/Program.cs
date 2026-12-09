using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using example_interfaces.srv;
using ROS2;
using unity2foxglove_foxrun_interfaces_v1.msg;

var runtime = Path.GetFullPath(args[0]);
var foxRunPlugins = Path.GetFullPath(args[1]);
var servicePlugins = Path.GetFullPath(args[2]);
var expectedRmw = args[3];
var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
if (paths.Contains(foxRunPlugins, StringComparer.OrdinalIgnoreCase) ||
    paths.Contains(servicePlugins, StringComparer.OrdinalIgnoreCase))
{
    throw new InvalidOperationException("An add-on directory is on PATH.");
}

GlobalVariables.RegisterNativeLibraryDirectory(runtime);
GlobalVariables.RegisterNativeLibraryDirectory(foxRunPlugins);
GlobalVariables.RegisterNativeLibraryDirectory(servicePlugins);
Ros2csLogger.LogLevel = LogLevel.WARNING;
Ros2cs.Init();
try
{
    var rmw = Ros2cs.GetRMWImplementation();
    if (rmw != expectedRmw)
        throw new InvalidOperationException($"Expected {expectedRmw}, got {rmw}.");

    using var node = Ros2cs.CreateNode("packaged_typesupport_probe");
    using var standard = node.CreatePublisher<std_msgs.msg.String>("/packaged_typesupport/standard");
    Console.WriteLine("Standard publisher constructed.");

    using var publisher = node.CreatePublisher<Phase181State48D288ED82F1Envelope>("/packaged_typesupport/foxrun");
    var received = false;
    using var subscription = node.CreateSubscription<Phase181State48D288ED82F1Envelope>(
        "/packaged_typesupport/foxrun", message => received |= message.Foxrun_sequence == 42);
    using var service = node.CreateService<AddTwoInts_Request, AddTwoInts_Response>("/packaged_typesupport/add",
        request => new AddTwoInts_Response { Sum = request.A + request.B });
    using var client = node.CreateClient<AddTwoInts_Request, AddTwoInts_Response>("/packaged_typesupport/add");

    using var envelope = new Phase181State48D288ED82F1Envelope { Foxrun_sequence = 42 };
    using var add = new AddTwoInts_Request { A = 7, B = 2 };
    Task<AddTwoInts_Response> pending = null;
    var deadline = Stopwatch.StartNew();
    while ((!received || pending == null || !pending.IsCompleted) && deadline.Elapsed < TimeSpan.FromSeconds(20))
    {
        if (!received)
            publisher.Publish(envelope);
        if (pending == null && client.TryWaitForService(TimeSpan.FromMilliseconds(100)))
            pending = client.CallAsync(add);
        Ros2cs.SpinOnce(node, 0.05);
    }
    if (!received || pending == null || !pending.IsCompleted)
        throw new TimeoutException("The FoxRun message or service response was not received.");
    using var response = pending.GetAwaiter().GetResult();
    if (response.Sum != 9)
        throw new InvalidOperationException($"Expected a service result of 9, got {response.Sum}.");

    NativeModules.RequireLoadedFrom(foxRunPlugins, "unity2foxglove_foxrun_interfaces_v1__rosidl_typesupport_fastrtps_c.dll");
    NativeModules.RequireLoadedFrom(servicePlugins, "example_interfaces__rosidl_typesupport_fastrtps_c.dll");
    Console.WriteLine($"PASS {rmw}: FoxRun publish/subscribe and isolated service/client.");
}
finally
{
    Ros2cs.Shutdown();
}

internal static class NativeModules
{
    internal static void RequireLoadedFrom(string directory, string filename)
    {
        var handle = GetModuleHandleW(filename);
        var buffer = new StringBuilder(32768);
        var length = handle == IntPtr.Zero ? 0 : GetModuleFileNameW(handle, buffer, buffer.Capacity);
        var actual = length == 0 ? "" : buffer.ToString();
        if (actual.StartsWith(@"\\?\", StringComparison.Ordinal))
            actual = actual.Substring(4);
        var expected = Path.Combine(directory, filename);
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Expected native module {expected}, found '{actual}'.");
        Console.WriteLine($"Loaded {filename} from the registered directory ({actual.Length} characters).");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr GetModuleHandleW(string moduleName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetModuleFileNameW(IntPtr module, StringBuilder path, int capacity);
}

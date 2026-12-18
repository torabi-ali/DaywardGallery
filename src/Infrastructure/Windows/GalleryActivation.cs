using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DaywardGallery.Infrastructure.Windows;

/// <summary>
/// Uses the named pipe to exchange requests with another gallery process.
/// </summary>
internal sealed class GalleryActivation(string pipeName)
{
    private const byte ShowGallery = 1;
    private const byte RequestUninstall = 2;
    private const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;

    /// <summary>
    /// Scopes activation requests to the current user, session, and data folder.
    /// </summary>
    public static GalleryActivation ForCurrentProcess()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        var profile = ProfileId(WindowsInstallation.DataDirectory);
        return new($"DaywardGallery-{identity.User!.Value}-{process.SessionId}-{profile}");
    }

    /// <summary>
    /// Derives a stable identifier from the normalized data folder path.
    /// </summary>
    internal static string ProfileId(string dataDirectory)
    {
        var dataPath = Path.GetFullPath(dataDirectory).ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dataPath)));
    }

    /// <summary>
    /// Tries to ask the running instance to show the gallery or start uninstalling.
    /// </summary>
    public bool TryRequest(int timeoutMilliseconds, bool uninstall = false)
    {
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, Options);
        try
        {
            client.Connect(timeoutMilliseconds);
            if (GetNamedPipeServerProcessId(client.SafePipeHandle, out var processId))
            {
                AllowSetForegroundWindow(processId);
            }
            client.WriteByte(uninstall ? RequestUninstall : ShowGallery);
            client.Flush();
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Dispatches incoming gallery and uninstall requests until cancellation.
    /// </summary>
    public async Task ListenAsync(Action showGallery, ILogger logger, CancellationToken stopping,
        Action? confirmUninstall = null)
    {
        try
        {
            using var server = new NamedPipeServerStream(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                Options);
            var request = new byte[1];
            while (!stopping.IsCancellationRequested)
            {
                await server.WaitForConnectionAsync(stopping).ConfigureAwait(false);
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                    timeout.CancelAfter(TimeSpan.FromSeconds(2));
                    if (await server.ReadAsync(request, timeout.Token).ConfigureAwait(false) == 1
                        && !stopping.IsCancellationRequested)
                    {
                        if (request[0] == ShowGallery)
                        {
                            showGallery();
                        }
                        else if (request[0] == RequestUninstall)
                        {
                            confirmUninstall?.Invoke();
                        }
                    }
                }
                catch (IOException)
                {
                    // A client can disconnect before sending the request.
                }
                catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
                {
                    // Let the next launch connect if this client sent nothing.
                }
                finally
                {
                    server.Disconnect();
                }
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not listen for requests to open the running gallery.");
        }
    }

    /// <summary>
    /// Gets the process ID of the server connected to the client pipe.
    /// </summary>
    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

    /// <summary>
    /// Allows the running gallery process to bring its window to the foreground.
    /// </summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);
}

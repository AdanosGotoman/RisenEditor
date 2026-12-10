using System.Diagnostics;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.DXGI.Debug;

namespace GenomeWorldEditor.Dx11.Rendering;

public class DxgiInfoManager : IDisposable
{
    private ulong next;
    private IDXGIInfoQueue? infoQueue;
    private bool disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="DxgiInfoManager"/> class.
    /// </summary>
    public DxgiInfoManager(IDXGIInfoQueue? infoQueue)
    {
        if (infoQueue != null && D3D11.SdkLayersAvailable())
        {
            this.infoQueue = infoQueue;
        }
        else
        {
            this.infoQueue = null;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposed)
        {
            if (disposing)
            {
                infoQueue?.Dispose();
                this.infoQueue = null;
            }

            disposed = true;
        }
    }

    /// <summary>
    /// Prints the messages from the info queue.
    /// </summary>
    public void PrintMessages()
    {
        if (infoQueue is null)
        {
            return;
        }

        var end = infoQueue.GetNumStoredMessages(DXGI.DebugAll);

        if (next < end)
        {
            Debug.WriteLine("\n--- BEGIN DXGI INFO MANAGER MESSAGES ---");
            for (ulong i = next; i < end; i++)
            {
                var message = infoQueue.GetMessage(DXGI.DebugAll, i);
                Debug.WriteLine(message.Description);
            }

            Debug.WriteLine("--- END DXGI INFO MANAGER MESSAGES ---\n");
        }
    }

    /// <summary>
    /// Sets the point from which new messages are collected.
    /// </summary>
    public void Set()
    {
        if (infoQueue is null)
        {
            return;
        }
        next = infoQueue.GetNumStoredMessages(DXGI.DebugAll);
    }
}

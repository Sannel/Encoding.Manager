using Microsoft.JSInterop;

namespace Sannel.Encoding.Manager.Web.Features.Shared.Services;

/// <summary>JS interop calls that report failure instead of throwing (circuit gone, browser refused, prerendering).</summary>
public static class JSRuntimeExtensions
{
	/// <summary>Calls a JS function and returns false when the call could not complete.</summary>
	public static async Task<bool> TryInvokeVoidAsync(this IJSRuntime js, string identifier, params object?[] args)
	{
		try
		{
			await js.InvokeVoidAsync(identifier, args);
			return true;
		}
		catch (Exception ex) when (ex is JSException or JSDisconnectedException or TaskCanceledException or InvalidOperationException)
		{
			return false;
		}
	}

	/// <summary>Copies <paramref name="text"/> to the clipboard; false when the browser did not allow it.</summary>
	public static Task<bool> TryCopyToClipboardAsync(this IJSRuntime js, string text) =>
		js.TryInvokeVoidAsync("navigator.clipboard.writeText", text);
}

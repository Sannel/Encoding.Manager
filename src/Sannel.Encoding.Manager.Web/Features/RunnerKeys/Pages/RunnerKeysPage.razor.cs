using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using MudBlazor;
using Sannel.Encoding.Manager.Web.Features.RunnerKeys.Components;
using Sannel.Encoding.Manager.Web.Features.RunnerKeys.Dto;
using Sannel.Encoding.Manager.Web.Features.RunnerKeys.Services;

namespace Sannel.Encoding.Manager.Web.Features.RunnerKeys.Pages;

/// <summary>Creates runners and generates, rotates and revokes their API keys.</summary>
public partial class RunnerKeysPage : ComponentBase
{
	[Inject]
	private IRunnerKeyService KeyService { get; set; } = default!;

	[CascadingParameter]
	private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

	[Inject]
	private NavigationManager NavigationManager { get; set; } = default!;

	[Inject]
	private IDialogService DialogService { get; set; } = default!;

	[Inject]
	private ISnackbar Snackbar { get; set; } = default!;

	private IReadOnlyList<RunnerKeyInfo> _runners = [];
	private bool _isLoading = true;
	private bool _isBusy;
	private ClaimsPrincipal _user = new();

	/// <summary>The plaintext key, held only in this circuit's memory right after create/rotate.</summary>
	private GeneratedRunnerKey? _revealed;

	private string ServerUrl => this.NavigationManager.BaseUri.TrimEnd('/');

	protected override async Task OnInitializedAsync()
	{
		if (this.AuthenticationStateTask is not null)
		{
			this._user = (await this.AuthenticationStateTask).User;
		}

		await this.ReloadAsync();
		this._isLoading = false;
	}

	private async Task AddRunnerAsync()
	{
		var dialog = await this.DialogService.ShowAsync<CreateRunnerDialog>("Add runner");
		var result = await dialog.Result;
		if (result is null || result.Canceled || result.Data is not string name)
		{
			return;
		}

		await this.RunBusyAsync(async () =>
		{
			this._revealed = await this.KeyService.CreateRunnerAsync(name, this._user);
			this.Snackbar.Add($"Runner \"{this._revealed.RunnerName}\" created. Copy its key now.", Severity.Success);
		});
	}

	private async Task RotateAsync(RunnerKeyInfo runner)
	{
		if (runner.HasKey)
		{
			var parameters = new DialogParameters<RunnerKeyConfirmDialog>
			{
				{ d => d.Message, $"A new key will be generated for \"{runner.Name}\" and its current key will stop working immediately." },
				{ d => d.Warning, "The runner stops authenticating until you update it with the new key." },
				{ d => d.ConfirmText, "Rotate" },
				{ d => d.ConfirmColor, Color.Warning },
			};
			if (!await this.ConfirmAsync("Rotate runner key?", parameters))
			{
				return;
			}
		}

		await this.RunBusyAsync(async () =>
		{
			this._revealed = await this.KeyService.RotateAsync(runner.RunnerId, this._user);
			this.Snackbar.Add($"New key generated for \"{runner.Name}\". Copy it now.", Severity.Success);
		});
	}

	private async Task RevokeAsync(RunnerKeyInfo runner)
	{
		var parameters = new DialogParameters<RunnerKeyConfirmDialog>
		{
			{ d => d.Message, $"The key for \"{runner.Name}\" will be deleted. The runner and its history are kept, and you can generate a new key later." },
			{ d => d.Warning, "The runner stops authenticating immediately." },
			{ d => d.ConfirmText, "Revoke" },
			{ d => d.ConfirmColor, Color.Error },
		};
		if (!await this.ConfirmAsync("Revoke runner key?", parameters))
		{
			return;
		}

		await this.RunBusyAsync(async () =>
		{
			await this.KeyService.RevokeAsync(runner.RunnerId);
			if (this._revealed?.RunnerId == runner.RunnerId)
			{
				this._revealed = null;
			}

			this.Snackbar.Add($"Key for \"{runner.Name}\" revoked.", Severity.Success);
		});
	}

	private void DismissReveal() => this._revealed = null;

	private async Task<bool> ConfirmAsync(string title, DialogParameters<RunnerKeyConfirmDialog> parameters)
	{
		var dialog = await this.DialogService.ShowAsync<RunnerKeyConfirmDialog>(title, parameters);
		var result = await dialog.Result;
		return result is { Canceled: false };
	}

	private async Task RunBusyAsync(Func<Task> action)
	{
		this._isBusy = true;
		try
		{
			await action();
		}
		catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
		{
			this.Snackbar.Add(ex.Message, Severity.Error);
		}
		finally
		{
			await this.ReloadAsync();
			this._isBusy = false;
		}
	}

	private async Task ReloadAsync() => this._runners = await this.KeyService.ListAsync();

	private static string Format(DateTimeOffset? value) => value?.ToLocalTime().ToString("g") ?? "Never";
}

#requires -Version 5.1
<#
Run against an isolated local API instance configured with the same PermitLimit.
See ../RateLimiting.md for startup instructions. No valid credentials are sent.
#>
[CmdletBinding()]
param(
	[uri] $BaseUri = 'http://127.0.0.1:5088',
	[ValidateRange(2, 1000)]
	[int] $PermitLimit = 3
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $BaseUri.IsLoopback -or $BaseUri.Scheme -notin @('http', 'https')) {
	throw 'This smoke test must target an isolated loopback HTTP(S) server.'
}
$baseAddress = $BaseUri.GetLeftPart([System.UriPartial]::Authority)
Add-Type -AssemblyName System.Net.Http
$handler = [System.Net.Http.HttpClientHandler]::new()
$handler.UseProxy = $false
$handler.UseCookies = $false
$handler.AllowAutoRedirect = $false
$client = [System.Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(10)

function Send-Request([string] $Method, [string] $Path) {
	$request = [System.Net.Http.HttpRequestMessage]::new(
		[System.Net.Http.HttpMethod]::new($Method), "$baseAddress$Path")
	$response = $null
	try {
		if ($Method -in @('POST', 'PUT', 'DELETE')) {
			$request.Content = [System.Net.Http.StringContent]::new(
				'{}', [System.Text.Encoding]::UTF8, 'application/json')
		}
		$response = $client.SendAsync($request).GetAwaiter().GetResult()
		$headers = @{}
		foreach ($header in $response.Headers) {
			$headers[$header.Key] = @($header.Value)
		}
		[pscustomobject]@{
			StatusCode = [int] $response.StatusCode
			Headers = $headers
			Content = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
		}
	}
	finally {
		if ($null -ne $response) {
			$response.Dispose()
		}
		$request.Dispose()
	}
}

function Assert-Status($Response, [int] $Expected, [string] $Label) {
	if ([int] $Response.StatusCode -ne $Expected) {
		throw "$Label`: expected HTTP $Expected, got $([int] $Response.StatusCode). Check the server's rate-limit settings and ensure no other clients are using it."
	}
}

function Get-RetryDelay($Response) {
	Assert-Status $Response 429 'Rate-limit rejection'
	$seconds = 0
	$header = @($Response.Headers['Retry-After'])[0]
	if (-not [int]::TryParse([string] $header, [ref] $seconds) -or $seconds -lt 1) {
		throw 'HTTP 429 must include a positive Retry-After delay in seconds.'
	}
	$body = $Response.Content | ConvertFrom-Json
	if ($body.error -ne 'Too many requests. Please try again later.') {
		throw 'HTTP 429 did not contain the expected JSON error.'
	}
	return $seconds
}

try {
	# Exhaust any partially used window, then wait for a clean, full window.
	$rejection = $null
	for ($i = 0; $i -le $PermitLimit; $i++) {
		$response = Send-Request GET '/'
		if ([int] $response.StatusCode -eq 429) {
			$rejection = $response
			break
		}
		Assert-Status $response 200 'Initial root request'
	}
	if ($null -eq $rejection) {
		throw "No rejection after $($PermitLimit + 1) requests. Confirm RateLimiting:PermitLimit=$PermitLimit."
	}
	Start-Sleep -Seconds ((Get-RetryDelay $rejection) + 1)

	# A fresh window must allow exactly PermitLimit requests without queuing.
	for ($i = 1; $i -le $PermitLimit; $i++) {
		Assert-Status (Send-Request GET '/') 200 "Allowed request $i"
	}

	# The same exhausted per-IP budget must cover every mapped API route/method.
	# Invalid public request bodies/query values prevent database changes if a check fails.
	$routes = @(
		@{ Method = 'GET'; Path = '/' }
		@{ Method = 'POST'; Path = '/api/auth/login' }
		@{ Method = 'POST'; Path = '/api/auth/register' }
		@{ Method = 'GET'; Path = '/api/auth/me' }
		@{ Method = 'GET'; Path = '/api/auth/login-attempts' }
		@{ Method = 'GET'; Path = '/api/parking-spaces?start=invalid&end=invalid' }
		@{ Method = 'GET'; Path = '/api/vehicles' }
		@{ Method = 'POST'; Path = '/api/vehicles' }
		@{ Method = 'DELETE'; Path = '/api/vehicles/1' }
		@{ Method = 'GET'; Path = '/api/reservations' }
		@{ Method = 'POST'; Path = '/api/reservations' }
		@{ Method = 'POST'; Path = '/api/reservations/1/cancel' }
		@{ Method = 'GET'; Path = '/api/antiforgery' }
		@{ Method = 'GET'; Path = '/api/admin/booking-statistics' }
		@{ Method = 'GET'; Path = '/api/admin/users' }
		@{ Method = 'POST'; Path = '/api/admin/users' }
		@{ Method = 'PUT'; Path = '/api/admin/users/rate-limit-smoke-test' }
		@{ Method = 'DELETE'; Path = '/api/admin/users/rate-limit-smoke-test' }
	)
	foreach ($route in $routes) {
		$rejection = Send-Request $route.Method $route.Path
		Assert-Status $rejection 429 "$($route.Method) $($route.Path)"
		$null = Get-RetryDelay $rejection
	}

	Start-Sleep -Seconds ((Get-RetryDelay $rejection) + 1)
	Assert-Status (Send-Request GET '/api/auth/me') 401 'Authorization after window reset'
	Assert-Status (Send-Request GET '/') 200 'Public endpoint after window reset'
	Write-Host 'PASS: request budget, all API route rejections, JSON, Retry-After, window reset, and authorization.'
}
finally {
	$client.Dispose()
}

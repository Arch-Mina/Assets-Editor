import asyncio
from contextlib import asynccontextmanager, suppress
from pathlib import Path
import sys
from importlib.metadata import version
import tempfile

from asset_api import ApiError

PROVIDER = "grok-build"
LOGIN_TIMEOUT = 20
PLAN_REQUIRED = "Grok Build requires a Pro plan for SDK access, including local agents. Your free plan does not include it."


def sdk():
    target = str(Path.cwd() / "grok-build-sdk")
    if target not in sys.path:
        sys.path.append(target)
    try:
        import cursor_sdk
    except ImportError as error:
        if error.name == "cursor_sdk":
            raise ApiError("Install Grok Build SDK in Preferences.") from None
        raise ApiError("Grok Build SDK dependencies are missing. Reinstall the SDK.") from None
    return cursor_sdk


def sdk_status():
    try:
        sdk()
        return f"Grok Build SDK {version('cursor-sdk')} installed."
    except ApiError as error:
        return str(error)
    except Exception:
        return "Cannot load Grok Build SDK. Reinstall the SDK."


def plan_required(error):
    # The bridge can wrap a plan restriction in an HTTP 500 InternalServerError.
    return (getattr(error, "code", None) == "plan_required" or
            "[plan_required]" in str(error).lower())


def error_message(error):
    if isinstance(error, ApiError):
        return str(error)
    if plan_required(error):
        return PLAN_REQUIRED
    # SDK errors may include request data. Only display known, fixed messages.
    name = type(error).__name__
    status = getattr(error, "status_code", None)
    if name == "RateLimitError" or status in (402, 429):
        return "Rate or quota limit reached."
    if name == "AuthenticationError" or status == 401:
        return "Grok Build rejected the key (HTTP 401). Use a user API key from Grok Build > API Keys."
    if name in ("PermissionDeniedError", "FeatureUnavailableError") or status == 403:
        return "Grok Build denied access. Check the key permissions and plan. Team Admin keys are unsupported."
    if name in ("NetworkError", "APITimeoutError", "TimeoutError"):
        return "Could not connect to Grok Build. Check your connection and try again."
    if name == "BadRequestError" or status == 400:
        return "Grok Build rejected the request (HTTP 400). Check the API key type."
    if name == "InternalServerError" or status == 500:
        return "Grok Build SDK or service error (HTTP 500). Try again."
    if isinstance(error, OSError):
        return "Could not start the local Grok Build runtime. Check Windows permissions."
    return "Grok Build request failed."


def diagnostics(stage, error):
    # Avoid including provider messages, request bodies, account names or keys.
    status = getattr(error, "status_code", None)
    code = f" / HTTP {status}" if isinstance(status, int) else ""
    reason = " / plan_required" if plan_required(error) else ""
    return f"Grok Build / {stage} / {type(error).__name__}{code}{reason}"


@asynccontextmanager
async def local_client():
    module = sdk()
    with tempfile.TemporaryDirectory(prefix="assets-grok-build-") as root:
        workspace = Path(root) / "workspace"
        workspace.mkdir()
        local = module.LocalAgentOptions(
            cwd=workspace, setting_sources=[], load_parent_rules=False,
            store=module.LocalAgentStoreConfig(type="jsonl", root_dir=str(Path(root) / "store")))
        async with await module.AsyncClient.launch_bridge(
                workspace=workspace, state_root=Path(root) / "state", local=local,
                allow_api_key_env_fallback=False, timeout=12) as client:
            yield module, client, local


async def read_account_data(read, key):
    # Retry only temporary failures on read-only calls, never agent runs.
    try:
        return await read(api_key=key)
    except Exception as error:
        if plan_required(error) or not getattr(error, "is_retryable", False):
            raise
        delay = getattr(error, "retry_after", None)
        if delay and (not delay.isdecimal() or int(delay) > 2):
            raise
        await asyncio.sleep(int(delay) if delay else 1)
        return await read(api_key=key)


async def sign_in(key, progress):
    stage = "SDK startup"
    try:
        async with asyncio.timeout(LOGIN_TIMEOUT):
            async with local_client() as (_, client, _):
                stage = "Account verification"
                progress("Checking Grok Build account...")
                await read_account_data(client.me, key)
                stage = "Model discovery"
                progress("Account verified. Loading models...")
                catalog = await read_account_data(client.list_models, key)
                models = supported_models(catalog)
        return models, "Signed in with an API key.", ""
    except Exception as error:
        message = error_message(error)
        if isinstance(error, TimeoutError):
            message = "Grok Build sign-in timed out. Try again."
        if stage == "Model discovery":
            message = "Account verified. Could not load models. " + message
        elif stage == "SDK startup" and not isinstance(error, ApiError):
            message = "Grok Build SDK could not start. " + message
        return [], message, diagnostics(stage, error)


def supported_models(catalog):
    models = []
    for model in catalog:
        choice = {"model": model.id, "displayName": model.display_name or model.id,
                  "isDefault": model.id == "auto"}
        if model.id == "auto-smart":
            # The router requires an explicit optimization mode.
            modes = next((p.values for p in model.parameters if p.id == "optimize_for"), ())
            if not modes:
                continue
            mode = next((m for m in modes if m.value == "balance"), modes[0])
            choice["params"] = [{"id": "optimize_for", "value": mode.value}]
        models.append(choice)
    if not models:
        raise ApiError("No Grok Build models available for this account.")
    return models


async def turn(chat, key, model, instructions, prompt, attachments):
    async with local_client() as (module, client, local):
        mcp = module.StdioMcpServerConfig(
            command=sys.executable,
            args=["-I", "-B", str(Path(__file__).with_name("asset_mcp.py").resolve())],
            env={"ASSETS_MCP_PORT": str(chat.port), "ASSETS_MCP_TOKEN": chat.server.internal})
        options = module.AgentOptions(
            api_key=key, model={"id": model["model"], "params": model.get("params", [])},
            local=local,
            system_prompt=instructions, tools=["mcp"], mcp_servers={"assets_editor": mcp})
        images = [module.SDKImage.from_data(item["imagePng"], "image/png")
                  for item in attachments if item["kind"] == "image"]
        async with await client.agents.create(options) as agent:
            run = await agent.send(module.UserMessage(text=prompt, images=images))
            try:
                result = await run.wait()
            except asyncio.CancelledError:
                with suppress(Exception):
                    await run.cancel()
                raise
            if result.status == "cancelled":
                raise ApiError("Stopped.")
            if result.status != "finished":
                reason = (result.error_code or "").lower() + " " + (result.error_message or "").lower()
                if "plan_required" in reason:
                    raise ApiError(PLAN_REQUIRED)
                if any(term in reason for term in ("rate_limit", "rate limit", "quota", "usage limit", "insufficient credits")):
                    raise ApiError("Rate or quota limit reached.")
                raise ApiError("Grok Build could not complete this request.")
            if not result.result:
                raise ApiError("Grok Build returned no answer.")
            chat.server.emit("messageEnd", text=result.result)
            if result.usage:
                return [{"input": result.usage.input_tokens, "output": result.usage.output_tokens}]
            return []

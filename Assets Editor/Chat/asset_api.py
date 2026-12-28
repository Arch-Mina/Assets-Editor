import asyncio
import http.client
import json
import re
from urllib.parse import quote, urlencode

from asset_mcp import NAMES, TOOLS

HOSTS = {
    "openai": "api.openai.com",
    "anthropic": "api.anthropic.com",
    "google": "generativelanguage.googleapis.com",
    "grok": "api.grok.com",
    "deepseek": "api.deepseek.com",
}


class ApiError(Exception):
    pass


def error_message(error):
    if isinstance(error, ApiError):
        return str(error)
    if isinstance(error, (OSError, http.client.HTTPException)):
        return "Could not connect to the API."
    return "Invalid API response. Check the selected model and try again."


def response_error(provider, response, body):
    status = response.status
    if status in (402, 429):
        return ApiError("Rate or quota limit reached.")
    if status == 400:
        # Classify provider errors without displaying raw responses or echoed credentials.
        try:
            error = json.loads(response.read(65536)).get("error")
            message = str(error.get("message", "") if isinstance(error, dict) else error).lower()
        except (ValueError, AttributeError):
            message = ""
        if any(term in message for term in ("credit balance", "insufficient balance", "insufficient credits",
                                           "quota", "rate limit", "spending limit", "out of credits")):
            return ApiError("Rate or quota limit reached.")
    if provider == "grok" and not body and status in (400, 401, 403):
        return ApiError(f"Grok rejected the sign-in (HTTP {status}). Use an API key from the Grok developer console.")
    if status in (401, 403):
        return ApiError("Check the API key and its permissions.")
    if status == 400:
        if "tool" in message or "schema" in message:
            return ApiError("The model rejected the asset tools (HTTP 400). Select a model with tool support.")
        if "image" in message:
            return ApiError("The model rejected an image (HTTP 400). Check its size and model support.")
        if "max_tokens" in message or "too long" in message:
            return ApiError("The request exceeds a model token limit (HTTP 400).")
    if status == 404 and body:
        return ApiError("Model unavailable for this API key (HTTP 404). Refresh accounts and select another model.")
    return ApiError(f"API request failed (HTTP {status}).")


def request(provider, key, path, body=None):
    headers = {"Content-Type": "application/json"}
    if provider == "google":
        headers["x-goog-api-key"] = key
    elif provider == "anthropic":
        headers.update({"x-api-key": key, "anthropic-version": "2023-06-01"})
    else:
        headers["Authorization"] = "Bearer " + key
    connection = http.client.HTTPSConnection(HOSTS[provider], timeout=120 if body else 20)
    try:
        connection.request("POST" if body else "GET", path, json.dumps(body) if body else None, headers)
        response = connection.getresponse()
        if response.status >= 300:
            raise response_error(provider, response, body)
        return json.loads(response.read()), dict((k.lower(), v) for k, v in response.getheaders())
    finally:
        connection.close()


def list_models(provider, key):
    path = "/v1beta/models" if provider == "google" else "/v1/models"
    models = {}
    for _ in range(20):
        data, _ = request(provider, key, path)
        for item in data["models" if provider == "google" else "data"]:
            model = item["name"].removeprefix("models/") if provider == "google" else item["id"]
            if provider == "google" and ("generateContent" not in item.get("supportedGenerationMethods", [])
                    or not model.startswith("gemini-") or model.startswith(("gemini-1.", "gemini-2.0"))):
                continue
            if provider == "openai" and not model.startswith(("gpt-4", "gpt-5", "gpt-6", "o1", "o3", "o4")):
                continue
            if provider == "grok" and not model.startswith("grok-"):
                continue
            if re.search(r"audio|realtime|image|video|embedding|transcri|tts|moderation|speech|live|computer-use|search-preview", model):
                continue
            models[model] = {"model": model, "displayName": item.get("displayName", item.get("display_name", model))}
        if provider == "google" and data.get("nextPageToken"):
            path = "/v1beta/models?" + urlencode({"pageToken": data["nextPageToken"]})
        elif provider == "anthropic" and data.get("has_more"):
            path = "/v1/models?" + urlencode({"after_id": data["last_id"]})
        else:
            break
    if not models:
        raise ApiError("No compatible chat models available.")

    def model_order(item):
        model = item["model"]
        preview = bool(re.search("preview|beta|experimental|reasoner", model))
        preferred = provider == "google" and bool(re.fullmatch(r"gemini-[0-9.]+-flash", model))
        return preview, not preferred, model

    return sorted(models.values(), key=model_order)


def limits(headers):
    rows = []
    for kind in ("requests", "tokens"):
        for prefix in ("x-ratelimit-", "anthropic-ratelimit-"):
            total = headers.get(f"{prefix}limit-{kind}", headers.get(f"{prefix}{kind}-limit", ""))
            left = headers.get(f"{prefix}remaining-{kind}", headers.get(f"{prefix}{kind}-remaining", ""))
            if total.isdecimal() and left.isdecimal() and int(total) > 0:
                rows.append(dict(kind=kind, remaining=100 * int(left) / int(total),
                                 total=int(total), used=int(total)-int(left)))
                break
    return rows


def tool_definitions(provider):
    if provider == "anthropic":
        return [dict(name=t["name"], description=t["description"], input_schema=t["inputSchema"]) for t in TOOLS]
    functions = [dict(name=t["name"], description=t["description"], parameters=t["inputSchema"]) for t in TOOLS]
    if provider == "google":
        for function in functions:
            function["parametersJsonSchema"] = function.pop("parameters")
        return [{"functionDeclarations": functions}]
    return [dict(type="function", function=f) for f in functions]


async def invoke(server, session, name, args):
    if name not in NAMES or not isinstance(args, dict):
        return {"error": "Invalid asset tool call."}
    ticket = server.next_id()
    future = asyncio.get_running_loop().create_future()
    server.pending[ticket] = future
    try:
        server.emit("tool", id=ticket, session=session, external=False, name=name, arguments=args)
        reply = await future
        return reply.get("result", {"error": reply.get("error")})
    finally:
        server.pending.pop(ticket, None)
        if future.cancelled():
            server.emit("toolCancelled", id=ticket)


async def turn(server, provider, key, model, instructions, prompt, attachments):
    google = provider == "google"
    anthropic = provider == "anthropic"
    images = provider != "deepseek" and "text" not in model and "code" not in model
    parts = [{"text": prompt}] if google else [{"type": "text", "text": prompt}]
    for item in attachments:
        if item["kind"] != "image" or not images:
            continue
        png = item["imagePng"]
        if google:
            parts.append({"inlineData": {"mimeType": "image/png", "data": png}})
        elif anthropic:
            parts.append({"type": "image", "source": {"type": "base64", "media_type": "image/png", "data": png}})
        else:
            parts.append({"type": "image_url", "image_url": {"url": "data:image/png;base64," + png}})
    messages = [{"role": "user", "content": parts if len(parts) > 1 else prompt}]
    body = {"model": model, "tools": tool_definitions(provider), "messages": messages}
    path = "/v1/chat/completions"
    if google:
        path = "/v1beta/models/" + quote(model, safe="") + ":generateContent"
        messages = [{"role": "user", "parts": parts}]
        body = {"contents": messages, "systemInstruction": {"parts": [{"text": instructions}]}, "tools": body["tools"]}
    elif anthropic:
        path = "/v1/messages"
        body.update(system=instructions, max_tokens=8192)
    else:
        messages.insert(0, {"role": "system", "content": instructions})
        if provider == "openai":
            body["store"] = False
    session = server.next_id()
    usage = []
    for _ in range(32):
        try:
            data, headers = await asyncio.to_thread(request, provider, key, path, body)
        except ApiError as error:
            if "HTTP 404" in str(error):
                raise ApiError(f"{model}: {error}") from None
            raise
        server.emit("limits", provider=provider, rows=limits(headers))
        if google:
            answer = data["candidates"][0]["content"]
            blocks = answer["parts"]
            calls = [b["functionCall"] for b in blocks if "functionCall" in b]
            counts = data.get("usageMetadata", {})
            used = (counts.get("promptTokenCount"), counts.get("candidatesTokenCount"))
        elif anthropic:
            blocks = data["content"]
            answer = {"role": "assistant", "content": blocks}
            calls = [b for b in blocks if b["type"] == "tool_use"]
            counts = data.get("usage", {})
            used = (counts.get("input_tokens"), counts.get("output_tokens"))
        else:
            answer = data["choices"][0]["message"]
            blocks = [{"text": answer.get("content") or answer.get("refusal") or ""}]
            calls = answer.get("tool_calls") or []
            counts = data.get("usage", {})
            used = (counts.get("prompt_tokens"), counts.get("completion_tokens"))
        usage.append(dict(input=used[0], output=used[1]) if all(type(n) is int for n in used) else {})
        text = "\n".join(b["text"] for b in blocks if b.get("text") and not b.get("thought"))
        if text:
            server.emit("messageEnd", text=text)
        if not calls:
            if not text:
                raise ApiError("The model returned no answer.")
            return usage
        messages.append(answer)
        results = []
        for call in calls:
            if google:
                name, args = call["name"], call.get("args", {})
            elif anthropic:
                name, args = call["name"], call["input"]
            else:
                name = call["function"]["name"]
                args = json.loads(call["function"]["arguments"])
            result = await invoke(server, session, name, args)
            if isinstance(result, dict) and result.get("error") == "User rejected the change. Stop editing.":
                raise ApiError("Change rejected.")
            if isinstance(result, dict) and "imagePng" in result and not images:
                result = {"error": "Image unavailable for this model."}
            if google:
                response = {"name": name, "response": result if isinstance(result, dict) else {"result": result}}
                if "id" in call:
                    response["id"] = call["id"]
                results.append({"functionResponse": response})
            elif anthropic:
                content = json.dumps(result, ensure_ascii=False)
                if isinstance(result, dict) and "imagePng" in result:
                    content = [{"type": "image", "source": {"type": "base64", "media_type": "image/png",
                                                           "data": result["imagePng"]}}]
                results.append(dict(type="tool_result", tool_use_id=call["id"], content=content))
            else:
                if isinstance(result, dict) and "imagePng" in result:
                    results.append({"type": "image_url", "image_url": {"url": "data:image/png;base64," + result["imagePng"]}})
                    result = {"name": result["name"], "image": "See the following image."}
                messages.append(dict(role="tool", tool_call_id=call["id"], content=json.dumps(result, ensure_ascii=False)))
        if google:
            messages.append(dict(role="user", parts=results))
        elif anthropic or results:
            messages.append(dict(role="user", content=results))
    raise ApiError("Too many tool calls.")

"""ASSETS editor MCP server and its stdio transport. Uses only Python's standard library."""

import asyncio
import contextlib
import json
import os
import secrets
import socket
import sys
import threading


def object_schema(properties, required=()):
    return {"type": "object", "properties": properties, "required": list(required),
            "additionalProperties": False}



CATEGORY = {"type": "string", "enum": ["outfit", "item", "effect", "missile"]}
ID = {"type": "integer", "minimum": 0, "maximum": 4294967295}
TEXT = {"type": "string"}
OBJECT = {"category": CATEGORY, "id": ID}
FLAGS = ("clip", "bottom", "top", "container", "cumulative", "usable", "forceuse", "multiuse",
         "liquidpool", "unpass", "unmove", "unsight", "avoid", "no_movement_animation", "take",
         "liquidcontainer", "hang", "rotate", "dont_hide", "translucent", "lying_object",
         "animate_always", "fullbank", "ignore_look", "wrap", "unwrap", "topeffect")


def tool(name, description, properties=None, required=()):
    return {"name": name, "description": description, "inputSchema": object_schema(properties or {}, required)}


TOOLS = [
    tool("editor_context", "Current client format, counts, selection, draft and revision."),
    tool("search_appearances", "Search saved objects by name fragment, ID, sprite or proficiency. Pages of 50.",
         {"category": CATEGORY, "query": TEXT, "sprite": ID, "proficiency": ID, "offset": ID}),
    tool("inspect_appearance", "Read flags and frame groups. Set draft for the open unsaved object.",
         {**OBJECT, "draft": {"type": "boolean"}}, OBJECT),
    tool("preview_appearance", "See an object's rendered animation frame, numbered from zero.",
         {**OBJECT, "frame": ID}, OBJECT),
    tool("preview_sprite", "Read a sprite as PNG. Modern sprite 0 is valid and protected.", {"id": ID}, ["id"]),
    tool("inspect_proficiency", "Read the bonus layout for a modern proficiency ID.", {"id": ID}, ["id"]),
    tool("search_bestiary", "Modern monsters and bosses by ID or name, including outfits. Pages of 50.",
         {"query": TEXT, "offset": ID}),
    tool("special_meanings", "List special meaning appearance IDs in the modern project."),
    tool("item_sounds", "Read a modern item's sound groups, thresholds and matching clip filenames.", {"id": ID}, ["id"]),
    tool("read_attachment", "Read text or PNG attached to this conversation by attachment ID.", {"id": TEXT}, ["id"]),
    tool("inspect_palette", "Find the 32 most frequent visible RGB colors across distinct modern sprites "
         "in one layer (default 0). Use these values for selective recoloring.", {**OBJECT, "layer": ID}, OBJECT),
    tool("edit_object", "Edit a modern object or duplicate it with changes. Use inspect_appearance first. "
         "Flags accept any protobuf flag by JSON name, including nested values. Null clears a flag. "
         "frameGroups replaces the complete frameGroup array from inspect_appearance, including timings and sprite IDs.",
         {**OBJECT, "revision": ID, "duplicate": {"type": "boolean"}, "name": TEXT, "description": TEXT,
          "flags": {"type": "object"}, "frameGroups": {"type": "array", "items": {"type": "object"}}},
         ["category", "id", "revision"]),
    tool("paint_sprites", "Draw or erase pixels in individual slots of a modern object. Group and slot are zero-based "
         "indices into frameGroup and spriteInfo.spriteId. Draw in order, from top left. Use #RRGGBBAA, alpha 00 erases. "
         "Width and height default to one. Each slot gets an independent sprite, preserving shared originals. "
         "Use preview_sprite for dimensions. Sprite 0 is protected. In chat, an optional image attachment ID "
         "replaces the full tile before drawing. Use the same dimensions as the original.",
         {**OBJECT, "revision": ID, "edits": {"type": "array", "items": object_schema({
             "group": ID, "slot": ID, "attachment": TEXT, "draw": {"type": "array", "items": object_schema({
                 "x": ID, "y": ID, "width": ID, "height": ID, "color": TEXT}, ["x", "y", "color"])}
         }, ["group", "slot"])}}, ["category", "id", "revision", "edits"]),
    tool("recolor_sprites", "Recolor an entire modern appearance across all directions and frames. "
         "Use #RRGGBB color and current revision. Default tint preserves shading. Optional source replaces "
         "only matching RGB pixels with per-channel tolerance. Strength defaults to 100 percent. "
         "Outfits default to base layer 0 to preserve masks. Other categories default to all layers. "
         "Requires approval. Preserves alpha, shared originals and sprite 0.",
         {**OBJECT, "revision": ID, "color": TEXT, "source": TEXT, "layer": ID,
          "strength": {"type": "integer", "minimum": 1, "maximum": 100},
          "tolerance": {"type": "integer", "minimum": 0, "maximum": 255}},
         ["category", "id", "revision", "color"]),
    tool("update_appearance", "Request user approval for a reversible modern appearance edit. "
         "Provide current revision. Only supplied fields change. False clears a flag. Never compiles.",
         {**OBJECT, "revision": ID, "name": TEXT, "description": TEXT,
          "flags": object_schema({flag: {"type": "boolean"} for flag in FLAGS})},
         ["category", "id", "revision"]),
]
NAMES = {tool["name"] for tool in TOOLS}
PUBLIC_TOOLS = [tool for tool in TOOLS if tool["name"] != "read_attachment"]
VERSIONS = ("2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05")


def encode(message):
    return (json.dumps(message, separators=(",", ":"), ensure_ascii=True) + "\n").encode("ascii")


class AssetServer:
    def __init__(self, emit):
        self.emit = emit
        self.internal = secrets.token_urlsafe(32)
        self.invite = None
        self.guest = None
        self.sequence = 0
        self.pending = {}

    def revoke(self):
        self.invite = None
        if self.guest:
            self.guest.close()
            self.guest = None

    def invite_reader(self):
        self.revoke()
        self.invite = secrets.token_urlsafe(32)
        self.expires = asyncio.get_running_loop().time() + 120
        return self.invite

    def next_id(self):
        self.sequence += 1
        return self.sequence

    def reply(self, message):
        future = self.pending.get(message["id"])
        if future and not future.done():
            future.set_result(message)

    async def serve(self, reader, writer):
        session = self.next_id()
        calls = {}
        initialized = False

        def send(key, field, value):
            writer.write(encode({"jsonrpc": "2.0", "id": key, field: value}))

        async def call(key, params):
            ticket = self.next_id()
            future = asyncio.get_running_loop().create_future()
            self.pending[ticket] = future
            try:
                self.emit("tool", id=ticket, session=session, external=not internal,
                          name=params["name"], arguments=params.get("arguments", {}))
                reply = await future
                failed = "error" in reply
                result = reply.get("result")
                if not failed and "imagePng" in result:
                    content = [{"type": "text", "text": result["name"]},
                               {"type": "image", "data": result["imagePng"], "mimeType": "image/png"}]
                else:
                    value = reply["error"] if failed else json.dumps(result, ensure_ascii=False)
                    content = [{"type": "text", "text": value}]
                send(key, "result", {"content": content, "isError": failed})
                await writer.drain()
            finally:
                self.pending.pop(ticket, None)
                calls.pop(key, None)
                if future.cancelled():
                    self.emit("toolCancelled", id=ticket)

        try:
            secret = (await asyncio.wait_for(reader.readline(), 5)).strip()
            internal = secrets.compare_digest(secret, self.internal.encode())
            if not internal:
                if (not self.invite or asyncio.get_running_loop().time() > self.expires
                        or not secrets.compare_digest(secret, self.invite.encode())):
                    return
                self.invite = None
                self.guest = writer
                self.emit("guest", connected=True)
            while line := await reader.readline():
                request = json.loads(line)
                key = request.get("id")
                method = request.get("method")
                params = request.get("params", {})
                if key is None:
                    if method == "notifications/cancelled":
                        task = calls.get(params.get("requestId"))
                        if task:
                            task.cancel()
                    continue
                if method == "initialize":
                    version = params.get("protocolVersion")
                    send(key, "result", {"protocolVersion": version if version in VERSIONS else VERSIONS[0],
                         "capabilities": {"tools": {}}, "serverInfo": {"name": "assets-editor", "version": "1.0"}})
                    initialized = True
                elif not initialized:
                    send(key, "error", {"code": -32600, "message": "Initialize the MCP connection first."})
                elif method == "ping":
                    send(key, "result", {})
                elif method == "tools/list":
                    send(key, "result", {"tools": TOOLS if internal else PUBLIC_TOOLS})
                elif method == "tools/call":
                    name = params.get("name")
                    allowed = (name in NAMES if internal else
                               self.guest is writer and any(t["name"] == name for t in PUBLIC_TOOLS))
                    if len(calls) >= 16 or not allowed or key in calls or not isinstance(params.get("arguments", {}), dict):
                        send(key, "error", {"code": -32602, "message": "Invalid tool call."})
                    else:
                        calls[key] = asyncio.create_task(call(key, params))
                else:
                    send(key, "error", {"code": -32601, "message": "Unknown method."})
                await writer.drain()
        except (ConnectionError, ValueError, TypeError, AttributeError, asyncio.TimeoutError):
            pass
        finally:
            for task in list(calls.values()):
                task.cancel()
            if self.guest is writer:
                self.guest = None
                self.emit("guest", connected=False)
            writer.close()


def relay():
    """Codex and other MCP clients start this process with a private editor endpoint."""
    with socket.create_connection(("127.0.0.1", int(os.environ["ASSETS_MCP_PORT"])), 5) as connection:
        connection.settimeout(None)
        connection.sendall(os.environ["ASSETS_MCP_TOKEN"].encode("ascii") + b"\n")

        def upload():
            try:
                while chunk := os.read(sys.stdin.fileno(), 65536):
                    connection.sendall(chunk)
            finally:
                with contextlib.suppress(OSError):
                    connection.shutdown(socket.SHUT_WR)

        threading.Thread(target=upload, daemon=True).start()
        while chunk := connection.recv(65536):
            sys.stdout.buffer.write(chunk)
            sys.stdout.buffer.flush()


if __name__ == "__main__":
    relay()

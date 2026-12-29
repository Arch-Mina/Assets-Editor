"""Offline checks for the Asset Chat companion. No CLI, account or model required."""

import asyncio
import json
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "Assets Editor" / "Chat"))
import asset_chat
from asset_mcp import AssetServer, MCP_LIMIT, encode


class ChatTests(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self):
        self.events = asyncio.Queue()
        self.server = AssetServer(lambda event, **data: self.events.put_nowait((event, data)))
        self.listener = await asyncio.start_server(self.server.serve, "127.0.0.1", 0)
        self.addCleanup(self.listener.close)

    async def connect(self, key):
        self.reader, self.writer = await asyncio.open_connection(*self.listener.sockets[0].getsockname())
        async def close(writer):
            writer.close()
            await writer.wait_closed()
        self.addAsyncCleanup(close, self.writer)
        self.writer.write((key + "\n").encode())
        await self.writer.drain()

    def send(self, method, **params):
        self.writer.write(encode(dict(jsonrpc="2.0", id=1, method=method, params=params)))

    async def receive(self):
        return json.loads(await asyncio.wait_for(self.reader.readline(), 2))

    async def initialize(self, **params):
        self.send("initialize", protocolVersion="2025-03-26", **params)
        self.assertEqual((await self.receive())["result"]["protocolVersion"], "2025-03-26")
        self.send("tools/list")
        return {t["name"] for t in (await self.receive())["result"]["tools"]}

    async def test_relay_recovers_without_replaying_edit(self):
        connections = []

        async def disconnect_on_edit(reader, writer):
            connections.append(writer)
            if len(connections) == 1:
                await reader.readline()
                init = json.loads(await reader.readline())
                writer.write(encode(dict(jsonrpc="2.0", id=init["id"], result={})))
                await writer.drain()
                edit = json.loads(await reader.readline())
                self.assertEqual(edit["params"]["name"], "paint_sprites")
                writer.transport.abort()
            else:
                await self.server.serve(reader, writer)

        listener = await asyncio.start_server(disconnect_on_edit, "127.0.0.1", 0, limit=MCP_LIMIT)
        self.addCleanup(listener.close)
        process = await asyncio.create_subprocess_exec(
            sys.executable, "-I", "-B", str(Path(asset_chat.__file__).with_name("asset_mcp.py")),
            env=dict(os.environ, ASSETS_MCP_PORT=str(listener.sockets[0].getsockname()[1]),
                     ASSETS_MCP_TOKEN=self.server.internal),
            stdin=asyncio.subprocess.PIPE, stdout=asyncio.subprocess.PIPE)

        async def call(key, method, **params):
            process.stdin.write(encode(dict(jsonrpc="2.0", id=key, method=method, params=params)))
            await process.stdin.drain()
            reply = json.loads(await asyncio.wait_for(process.stdout.readline(), 5))
            self.assertEqual(reply["id"], key)
            return reply

        try:
            await call(1, "initialize", protocolVersion="2025-03-26")
            self.assertIn("error", await call(2, "tools/call", name="paint_sprites"))
            self.assertIn("tools", (await call(3, "tools/list"))["result"])
            self.assertTrue(self.events.empty())
            self.assertEqual(len(connections), 2)
            oversized = await call(4, "tools/call", name="paint_sprites", arguments={"data": "x" * MCP_LIMIT})
            self.assertIn("8 MiB", oversized["error"]["message"])
            read = asyncio.create_task(call(5, "tools/call", name="editor_context",
                                            arguments={"data": "x" * (1 << 20)}))
            event, ticket = await asyncio.wait_for(self.events.get(), 5)
            self.assertEqual((event, ticket["name"]), ("tool", "editor_context"))
            self.server.reply(dict(id=ticket["id"], result={"revision": 70}))
            self.assertIn("result", await read)
            self.assertEqual(len(connections), 2)
        finally:
            process.stdin.close()
            await process.wait()

    async def test_internal(self):
        await self.connect(self.server.internal)
        self.send("tools/list")
        self.assertIn("error", await self.receive())
        tools = await self.initialize()
        self.assertIn("update_appearance", tools)
        self.assertIn("search_conversation", tools)
        self.assertIn("read_conversation_message", tools)
        self.assertNotIn("request_chat_history", tools)
        self.send("tools/call", name="preview_sprite", arguments={"id": 0})
        event, ticket = await asyncio.wait_for(self.events.get(), 2)
        self.assertEqual((event, ticket["arguments"], ticket["external"]), ("tool", {"id": 0}, False))
        self.server.reply(dict(id=ticket["id"], result={"name": "Sprite 0", "imagePng": "test"}))
        self.assertEqual((await self.receive())["result"]["content"][1]["type"], "image")
        self.send("tools/call", name="shell")
        self.assertIn("error", await self.receive())

    async def test_cancellation(self):
        await self.connect(self.server.internal)
        await self.initialize()
        self.send("tools/call", name="update_appearance")
        _, tool = await asyncio.wait_for(self.events.get(), 2)
        self.writer.write(encode(dict(jsonrpc="2.0", method="notifications/cancelled", params={"requestId": 1})))
        event, cancelled = await asyncio.wait_for(self.events.get(), 2)
        self.assertEqual(event, "toolCancelled")
        self.assertEqual(cancelled["id"], tool["id"])
        self.assertFalse(self.server.pending)

    async def test_external(self):
        await self.connect("invalid")
        self.assertFalse(await asyncio.wait_for(self.reader.readline(), 2))
        revoked = self.server.invite_reader()
        self.server.revoke()
        self.assertEqual((await self.events.get())[0], "mcp_agents")
        await self.connect(revoked)
        self.assertFalse(await asyncio.wait_for(self.reader.readline(), 2))
        invite = self.server.invite_reader()
        await self.connect(invite)
        async def approve():
            event, request = await self.events.get()
            self.assertEqual(event, "mcp_request")
            self.server.decide(request["id"], {"allow": True, "write": True})
        approval = asyncio.create_task(approve())
        tools = await self.initialize()
        await approval
        self.assertIn("editor_context", tools)
        self.assertIn("paint_sprites", tools)
        self.assertIn("edit_object", tools)
        self.assertIn("request_chat_history", tools)
        self.assertEqual((await self.events.get())[0], "mcp_cancel")
        self.assertEqual((await self.events.get())[0], "guest")
        self.send("tools/call", name="request_chat_history", arguments={"query": "mask"})
        self.assertIn("error", await self.receive())
        arguments = {"query": "mask", "userRequest": "Search Asset Chat history for the mask."}
        for reply in ({"error": "Denied"}, {"result": {"matches": []}}, {"error": "Denied"}):
            self.send("tools/call", name="request_chat_history", arguments=arguments)
            event, ticket = await asyncio.wait_for(self.events.get(), 2)
            self.assertEqual((event, ticket["external"], ticket["arguments"]), ("tool", True, arguments))
            self.server.reply(dict(id=ticket["id"], **reply))
            self.assertEqual((await self.receive())["result"]["isError"], "error" in reply)
        for restricted in ("read_attachment", "search_conversation", "read_conversation_message"):
            self.assertNotIn(restricted, tools)
            self.send("tools/call", name=restricted)
            self.assertIn("error", await self.receive())
        guest_reader = self.reader
        await self.connect(invite)
        self.assertFalse(await asyncio.wait_for(self.reader.readline(), 2))
        self.server.revoke()
        self.assertFalse(await asyncio.wait_for(guest_reader.readline(), 2))

    async def test_remembered_read_only(self):
        with tempfile.TemporaryDirectory() as folder:
            self.server.configure(folder, "demo", self.listener.sockets[0].getsockname()[1])
            await self.events.get()
            invite = self.server.invite_reader()
            await self.connect(invite)
            info = {"name": "Agent", "version": "1"}
            self.send("initialize", clientInfo=info)
            event, request = await asyncio.wait_for(self.events.get(), 2)
            self.assertEqual((event, request["name"]), ("mcp_request", "Agent 1"))
            self.server.decide(request["id"], {"allow": True, "remember": True})
            self.assertIn("demo", (await self.receive())["result"]["serverInfo"]["name"])
            self.send("tools/list")
            tools = {t["name"] for t in (await self.receive())["result"]["tools"]}
            self.assertNotIn("paint_sprites", tools)
            self.assertIn("request_chat_history", tools)
            self.send("tools/call", name="paint_sprites")
            self.assertIn("error", await self.receive())
            self.server.close()
            self.assertFalse(await self.reader.readline())
            self.server.agents.clear()
            self.server.configure(folder, "demo", self.listener.sockets[0].getsockname()[1])
            await self.connect(invite)
            self.assertEqual(tools, await self.initialize(clientInfo=info))
            await self.connect(invite)
            self.send("initialize", clientInfo={"name": "Imposter"})
            self.assertIn("error", await self.receive())
            self.server.revoke(next(iter(self.server.agents)))
            await self.connect(invite)
            self.assertFalse(await self.reader.readline())
            self.server.close()

    async def test_superseded_requests_and_cooldown(self):
        invite = self.server.invite_reader()
        await self.connect(invite)
        self.send("initialize", clientInfo={"name": "first"})
        _, first = await asyncio.wait_for(self.events.get(), 2)
        previous = self.reader
        await self.connect(invite)
        self.send("initialize", clientInfo={"name": "second"})
        self.assertIn("error", json.loads(await asyncio.wait_for(previous.readline(), 2)))
        self.assertEqual(await self.events.get(), ("mcp_cancel", {"id": first["id"]}))
        for attempt in range(5):
            if attempt:
                await self.connect(invite)
                self.send("initialize")
            event, request = await asyncio.wait_for(self.events.get(), 2)
            self.assertEqual(event, "mcp_request")
            self.server.decide(request["id"], {})
            self.assertIn("error", await self.receive())
            if attempt == 4:
                self.assertEqual((await self.events.get())[0], "mcp_cooldown")
            self.assertEqual((await self.events.get())[0], "mcp_cancel")
        self.assertGreater(self.server.cooldown_until, asyncio.get_running_loop().time() + 9)
        await self.connect(invite)
        self.send("initialize")
        self.assertIn("error", await self.receive())
        self.assertTrue(self.events.empty())
        self.server.cooldown_until = 0
        await self.connect(invite)
        self.send("initialize")
        _, request = await asyncio.wait_for(self.events.get(), 2)
        self.server.decide(request["id"], {"allow": True})
        self.assertIn("result", await self.receive())

    async def test_codex_compacts_only_when_needed(self):
        chat = asset_chat.Chat(self.server, 5000, ".")
        chat.models["codex"] = [{"model": "demo"}]
        chat.thread = "test"
        chat.codex_conversation = "conversation"
        chat.turn_provider = "codex"
        chat.busy = True
        message = dict(model="demo", session="test", text="test", effort="high", conversation="conversation")
        calls = []

        async def rpc(method, params):
            calls.append(method)
            if method == "thread/compact/start":
                chat.notify("turn/started", {"threadId": "test", "turn": {"id": "compact"}})
                chat.notify("turn/completed", {"threadId": "test", "turn": {"id": "compact", "status": "completed"}})
            return {"turn": {"id": "turn"}}

        chat.request = rpc
        with patch.object(asset_chat, "emit") as emit, patch.object(chat, "finish"):
            for turn in range(7):
                chat.busy = True
                chat.turn_provider = "codex"
                chat.notify("thread/tokenUsage/updated", {"threadId": "test", "tokenUsage": {
                    "modelContextWindow": 1000, "last": {"totalTokens": 799 if turn == 5 else 800},
                    "total": {"inputTokens": 10000, "outputTokens": 1000}}})
                await chat.start_turn(message)
                self.assertEqual(calls, ["turn/start"] * turn +
                                 (["thread/compact/start"] if turn == 6 else []) + ["turn/start"])
                self.assertTrue(chat.busy)
                chat.notify("turn/completed", {"threadId": "test", "turn": {"id": "turn", "status": "completed"}})
            emit.assert_any_call("activity", phase="compacted")
            chat.busy = True
            chat.turn_provider = "codex"
            await chat.start_turn(message)
            self.assertEqual(calls.count("thread/compact/start"), 1)
            chat.turns_since_compaction["test"] = 5
            chat.notify("item/completed", {"threadId": "test", "item": {"type": "contextCompaction"}})
            self.assertEqual(chat.turns_since_compaction["test"], 0)
            self.assertNotIn("test", chat.context_usage)

            async def reject_compaction(method, params):
                if method == "thread/compact/start":
                    raise RuntimeError("Unsupported method")
                return await rpc(method, params)

            chat.request = reject_compaction
            chat.context_usage["test"] = 0.9
            chat.turns_since_compaction["test"] = 5
            calls.clear()
            await chat.start_turn(message)
            self.assertEqual(calls, ["turn/start"])
            emit.assert_any_call("activity", phase="compactFailed")
            self.assertEqual(chat.turns_since_compaction["test"], 0)

    async def test_codex_turn(self):
        chat = asset_chat.Chat(self.server, 5000, ".")
        chat.models["codex"] = [{"model": "demo"}]
        requests = []

        async def rpc(method, params):
            requests.append((method, params))
            return {"thread": {"id": "test"}, "turn": {"id": "turn"}}

        chat.request = rpc
        message = dict(command="send", provider="codex", model="demo", session="", text="test",
                       context={"revision": 7}, effort="high", tier="fast", conversation="conversation")
        with patch.object(asset_chat, "emit") as emit:
            await chat.start_turn(message)
            self.assertEqual(requests[0][1]["sandbox"], "read-only")
            self.assertFalse(requests[0][1]["config"]["features"]["shell_tool"])
            self.assertEqual(requests[1][1]["serviceTier"], "fast")
            self.assertIn('"revision":7', requests[1][1]["input"][0]["text"])
            chat.busy = True
            chat.turn_provider = "codex"
            chat.turn = "turn"
            await chat.steer(dict(message, id="message"))
            self.assertEqual(requests[-1][0], "turn/steer")
            emit.assert_called_with("steerResult", id="message", error="")
            await chat.interrupt()
            self.assertEqual(requests[-1][0], "turn/interrupt")


if __name__ == "__main__":
    unittest.main()

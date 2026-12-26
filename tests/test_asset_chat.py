"""Offline checks for the Asset Chat companion. No CLI, account or model required."""

import asyncio
import json
from pathlib import Path
import sys
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "Assets Editor" / "Chat"))
import asset_chat
from asset_mcp import AssetServer, encode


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

    async def initialize(self):
        self.send("initialize", protocolVersion="2025-03-26")
        self.assertEqual((await self.receive())["result"]["protocolVersion"], "2025-03-26")
        self.send("tools/list")
        return {t["name"] for t in (await self.receive())["result"]["tools"]}

    async def test_internal(self):
        await self.connect(self.server.internal)
        self.send("tools/list")
        self.assertIn("error", await self.receive())
        self.assertIn("update_appearance", await self.initialize())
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
        await self.connect(revoked)
        self.assertFalse(await asyncio.wait_for(self.reader.readline(), 2))
        invite = self.server.invite_reader()
        await self.connect(invite)
        tools = await self.initialize()
        self.assertIn("editor_context", tools)
        self.assertIn("paint_sprites", tools)
        self.assertIn("edit_object", tools)
        for restricted in ("read_attachment",):
            self.assertNotIn(restricted, tools)
            self.send("tools/call", name=restricted)
            self.assertIn("error", await self.receive())
        guest_reader = self.reader
        await self.connect(invite)
        self.assertFalse(await asyncio.wait_for(self.reader.readline(), 2))
        self.server.revoke()
        self.assertFalse(await asyncio.wait_for(guest_reader.readline(), 2))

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

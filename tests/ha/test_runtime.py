"""Reconcile MQTT subscriptions across failures and concurrent manifests."""

import asyncio
import json
from types import SimpleNamespace
from unittest.mock import AsyncMock, Mock, patch

import pytest
from homeassistant.components import mqtt

from custom_components.hyundai_bridge.runtime import BridgeRuntime


@pytest.mark.parametrize("interrupt", [RuntimeError, asyncio.CancelledError])
async def test_partial_subscriptions_are_retried(hass, mqtt_mock, manifest, interrupt):
    runtime = BridgeRuntime(hass, "home", "entry")
    message = SimpleNamespace(payload=json.dumps(manifest))
    first = Mock()
    retry = [Mock() for _ in range(3)]
    with patch.object(
        mqtt, "async_subscribe", side_effect=[first, interrupt, *retry]
    ) as subscribe:
        with pytest.raises(interrupt):
            await runtime._manifest(message)
        first.assert_called_once_with()
        assert not runtime.vehicles
        await runtime._manifest(message)
        await runtime._manifest(message)
        assert subscribe.call_count == 5
        assert "example-ev" in runtime.vehicles
        runtime.async_stop()
        for unsubscribe in retry:
            unsubscribe.assert_called_once_with()


@pytest.mark.parametrize("stop", [False, True])
async def test_remove_during_subscribe(hass, mqtt_mock, manifest, stop):
    runtime = BridgeRuntime(hass, "home", "entry")
    started, release = asyncio.Event(), asyncio.Event()
    callbacks = []

    async def subscribe(*args, **kwargs):
        if len(callbacks) == 1:
            started.set()
            await release.wait()
        callbacks.append(Mock())
        return callbacks[-1]

    with patch.object(mqtt, "async_subscribe", subscribe):
        adding = asyncio.create_task(
            runtime._manifest(SimpleNamespace(payload=json.dumps(manifest)))
        )
        async with asyncio.timeout(2):
            await started.wait()
            if stop:
                runtime.async_stop()
            else:
                removing = asyncio.create_task(
                    runtime._manifest(
                        SimpleNamespace(
                            payload=json.dumps({**manifest, "vehicles": []})
                        )
                    )
                )
                await asyncio.sleep(0)
            release.set()
            await adding
            if not stop:
                await removing
        assert not runtime.vehicles
        assert not runtime._vehicle_subscriptions
        assert len(callbacks) == (2 if stop else 3)
        for unsubscribe in callbacks:
            unsubscribe.assert_called_once_with()


async def test_retained_state_waits_for_complete_subscription(
    hass, mqtt_mock, manifest, vehicle_state
):
    runtime = BridgeRuntime(hass, "home", "entry")

    async def subscribe(hass, topic, handler, qos):
        if topic.endswith("/state"):
            handler(SimpleNamespace(topic=topic, payload=json.dumps(vehicle_state)))
        assert not runtime.vehicles
        assert not runtime.states
        return Mock()

    with patch.object(mqtt, "async_subscribe", subscribe):
        await runtime._manifest(SimpleNamespace(payload=json.dumps(manifest)))
    assert "example-ev" in runtime.states
    runtime.async_stop()


@pytest.mark.parametrize("interrupt", [RuntimeError, asyncio.CancelledError])
async def test_existing_capabilities_update_before_interrupted_addition(
    hass, mqtt_mock, manifest, interrupt
):
    runtime = BridgeRuntime(hass, "home", "entry")
    existing = [Mock() for _ in range(3)]
    partial = Mock()
    retry = [Mock() for _ in range(3)]

    async def subscribe(hass, topic, handler, qos):
        if "/new-ev/" in topic:
            assert "unlock" not in runtime.vehicles["example-ev"].commands
        return await steps()

    steps = AsyncMock(side_effect=[*existing, partial, interrupt, *retry])
    with patch.object(mqtt, "async_subscribe", subscribe):
        await runtime._manifest(SimpleNamespace(payload=json.dumps(manifest)))
        assert "unlock" in runtime.vehicles["example-ev"].commands
        vehicle = manifest["vehicles"][0]
        vehicle["capabilities"]["commands"].remove("unlock")
        manifest["vehicles"].insert(
            0, {**vehicle, "vehicleId": "new-ev", "vin": "KMH00000000000002"}
        )
        message = SimpleNamespace(payload=json.dumps(manifest))
        with pytest.raises(interrupt):
            await runtime._manifest(message)
        assert "unlock" not in runtime.vehicles["example-ev"].commands
        assert "new-ev" not in runtime.vehicles
        assert "new-ev" not in runtime._vehicle_subscriptions
        partial.assert_called_once_with()
        await runtime._manifest(message)
        assert set(runtime.vehicles) == {"example-ev", "new-ev"}
        assert steps.await_count == 8
        runtime.async_stop()
        for unsubscribe in existing + retry:
            unsubscribe.assert_called_once_with()

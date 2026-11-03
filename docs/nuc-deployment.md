# NUC deployment

## Cached parked location — 2026-11-03

Source `fea7608`, image `registry.local/hyundai-bridge:20261103-cached-location`,
pinned to `sha256:ffe335aab581babbcd69379ded8db8268ffe4e6524f567d5520adbee5a244ab3`.
Only the Hyundai image reference changed in the existing Compose project. The
preceding Compose file is preserved as `compose.pre-location-20261103.yaml` on the
NUC; rollback restores its image `cfac289c…` and recreates only this service.

The bridge started at 10:08:11 UTC, reused its stored session without login or
renewal, discovered one vehicle and connected MQTT. Both cached vehicle status
and the separate cached parked-location request returned HTTP 200. Zero request
failures; next ordinary state poll 10:18:11 UTC. No vehicle wake or control was
sent. Credentials, volume, ports and security settings were preserved.

A temporary read-only MQTT observer verified valid latitude and longitude in
the retained normalized state and both fields in the retained manifest. These
enable the existing native HA GPS tracker without changing MQTT v1 or the HA
component. No coordinates were printed. Production HA itself was not inspected.
Temporary probe/observer files were removed from the NUC and container.

Validation: 150 .NET tests passed (three optional broker/HA checks skipped),
84 HA tests passed (two optional broker checks skipped), Ruff and diff checks
passed. Coverage includes stamped cached GET requests/token reuse, valid and
missing coordinate pairs, unavailable/rejected/malformed location responses,
account rate-limit cooldown, caller cancellation and native tracker mapping.

Target: Docker host `ha-bridges`, `192.168.1.67`, following the existing stacks under `/opt/ha-bridges`. Suggested stack directory: `/opt/ha-bridges/hyundai-bridge`.

## Initial deployment — 2026-10-07

Source commit: `93a9bdf`. Runtime: .NET 11 RC1.

Image built locally for `linux/amd64` and pushed through the existing Docker registry trust configuration:

```text
registry.local/hyundai-bridge:20261007-net11rc1-93a9bdf
registry.local/hyundai-bridge@sha256:1f4606f9fd4d9ac17194b1063d7ed145aee34e460df1a628047925b8f15ef51b
```

**Deployed through authenticated Arcane on 2026-10-07 at 06:28 UTC.** Project `hyundai-bridge`, directory `/opt/ha-bridges/hyundai-bridge`, container `hyundai-bridge-hyundai-bridge-1`. The production Compose file uses the digest above and omits `build`. It uses the existing MQTT broker; no broker or published port was added. No existing stack was changed or restarted.

Verified on the NUC:

- Exact published image, .NET `11.0.0-rc.1.26425.128`, user/group 1654, read-only root filesystem, `unless-stopped` restart policy.
- `/data` permissions 0700 and `session.json` permissions 0600, both owned by 1654, in the persistent `hyundai-bridge_bridge-data` volume.
- Real Hyundai authentication succeeded; discovery returned zero vehicles, as expected for the currently unlinked account.
- A separate authenticated MQTT subscription received retained `hyundai/v1/bridges/home/availability = online` and the v1 manifest with an empty vehicle list. The bridge ID was unused before installation.
- A controlled restart of only this container published `offline`, then `online`. Subsequent vehicle discovery succeeded without another authentication event, reusing the stored session.
- Container memory was approximately 22–25 MB after startup/restart. All eight containers remained running.

The HA custom integration has not been installed on the production HA instance in this deployment. Vehicle state and commands still require a linked-car acceptance test; deployment does not claim those features are verified.

The project credentials are stored outside Git in Arcane's `.env`. Its host file permissions are not yet verified or tightened to 0600: the Arcane manager image has no `/bin/sh`. A narrowly scoped temporary helper to check/set these permissions is awaiting user approval. The private token-volume permissions above were verified inside the bridge container.

## Connection dashboard — 2026-10-07

Source commit `386e835`, .NET/ASP.NET Core 11 RC1:

```text
registry.local/hyundai-bridge:20261007-connection-ui
registry.local/hyundai-bridge@sha256:eb799186d12a3cdd577a94e8299c7bba28f87b0af9ec5b63bb88dbaafc402c92
```

Deployed through Arcane at 06:57 UTC by changing only this project's image and adding
the HTTP port binding `192.168.1.67:8076:8080`. Credentials, MQTT settings and the
existing data volume were preserved. The container uses the exact new digest, user
`app` and the existing restart policy. All eight containers remained running.

The read-only dashboard is available at **http://192.168.1.67:8076/** on the home
network, as requested. Browser verification showed a real discovery response with
HTTP 200 in approximately 282 ms, zero linked vehicles, connected MQTT, a reused
stored session, zero new logins/renewals, and the next poll ten minutes later.
Repeated page updates left the Hyundai request count at one. Only aggregate
connection/session/request metadata is exposed; no vehicle/account identifiers or
credentials. This does not verify vehicle state or remote commands.

Rollback: restore the initial image digest above and remove the HTTP port binding
in this Arcane project's Compose configuration, then redeploy only this project.
Keep the existing credentials and data volume.

## 60-second discovery polling (superseded) — 2026-10-07

This release mistakenly applied the requested vehicle-status interval to discovery,
waiting 60 seconds after each successful list read. It is superseded by the correction
below. API-failure backoff remained 10/20/40/60 minutes (or a longer `Retry-After`),
and the forced-refresh cooldown remains ten minutes. The adapter still retrieves
the vehicle list; real vehicle status and controls require later implementation
and linked-vehicle verification. Push is deferred.

```text
registry.local/hyundai-bridge:20261007-poll-60s
registry.local/hyundai-bridge@sha256:2c282b8c08eedad0ab57ea76d2d297e24d34059dc286e686d98b80de281c64d8
```

Deployed through Arcane, changing only this project's image digest. The final
container started at 07:22:10 UTC. Port binding, credentials and persistent volume
were preserved. The dashboard showed successful HTTP 200 discovery, connected
MQTT, a reused session with zero new logins/renewals, and a next poll 60 seconds
later. Its interval label now reads `Cache · 1 min normalt`.

Two successful discovery calls were observed at 07:22:10 and 07:23:10 UTC,
followed by a next scheduled read at 07:24:10 UTC. No HTTP/network failures or
429 responses occurred during this check. Arcane showed all eight containers
running and this service using the new image digest. Local .NET validation:
62 tests passed; the two broker-dependent tests were skipped without a test broker.

Rollback: restore the connection-dashboard digest above in this project's Compose
image and redeploy. Preserve the credentials, port binding and data volume.

## Discovery interval correction (superseded) — 2026-10-07

The user clarified that one-minute polling applies to vehicle status, not the
vehicle list. Discovery is now restored to ten minutes, independent of vehicle
count. The scheduler names this explicitly as `DiscoveryInterval`; the dashboard
label reads `Fordonslista · 10 min`. The requested one-minute cached-status cadence
is documented for the pending state adapter. It is not implemented by changing
discovery cadence when a car appears.

```text
registry.local/hyundai-bridge:20261007-discovery-10m
registry.local/hyundai-bridge@sha256:56ca4365859fde20825bc192f628ce0131cfc5cf2af15f41df7edf2a22a296f5
```

Deployed through Arcane by changing only this project's image digest. Successful
discovery was observed at 07:32:44 UTC, with the next read scheduled at 07:42:44 UTC.
MQTT was connected and the stored session reused, with zero HTTP/network errors
or 429 responses. Local .NET tests: 62 passed; the two broker-dependent tests were
skipped without a test broker. Vehicle-state retrieval and controls remain pending.

Rollback: restore the connection-dashboard image (`eb799186…`) and redeploy this
project, preserving credentials, port binding and data volume. That version also
uses ten-minute discovery; the superseded minute-discovery image is not the
recommended rollback.

## Startup-only discovery (superseded retry policy) — 2026-10-07

Vehicle discovery now runs at startup only. After a successful response, including
an empty garage, no further list read is scheduled until the bridge restarts.
Startup failures keep the existing bounded 10/20/40/60-minute backoff and honor a
longer `Retry-After`. MQTT continues running after discovery succeeds.

```text
registry.local/hyundai-bridge:20261007-startup-discovery
registry.local/hyundai-bridge@sha256:e77a60324d720c58eb95bf2fddbdf6eddc6221491eaeaba6c160888b70593c42
```

Deployed through Arcane by changing only this project's image digest. The bridge
started at 17:48:50 UTC and successful discovery at 17:48:51 UTC found one linked
vehicle. The status endpoint reported one HTTP 200 discovery request, zero errors,
connected MQTT, a reused stored session and `nextPollAt: null`. Browser verification
showed `Fordonslista · Vid uppstart` and `Ingen planerad`. Local .NET tests: 64 passed;
the two broker-dependent tests were skipped without a test broker. Real vehicle
state retrieval and controls remain pending; the requested 60-second vehicle-state
cadence is separate from discovery.

Rollback: restore the previous ten-minute-discovery image digest (`56ca4365…`) and
redeploy only this project. Preserve credentials, port binding and data volume.

## At most five startup attempts — 2026-10-07

Startup discovery is limited to five attempts in total (the initial attempt plus
four retries). Failed attempts wait 10/20/40/60 minutes, or a longer Hyundai
`Retry-After`. A fifth failure clears the next scheduled read; the bridge stays
running with MQTT connected and must be restarted to retry discovery. Logs and
the dashboard indicate that discovery has stopped. A successful response still
stops further list reads immediately.

```text
registry.local/hyundai-bridge:20261007-discovery-5-attempts
registry.local/hyundai-bridge@sha256:dc15ffa9ad87584f91b6ee2ae444ba8bce61b42478a51415884a4cafaca419e9
```

Deployed through Arcane by changing only the image digest. Startup at 17:53:41 UTC
and discovery at 17:53:42 UTC returned one vehicle with HTTP 200, connected MQTT,
zero errors and no next scheduled list read. The deployed dashboard shows the
five-attempt limit. Local tests: 65 passed, two existing broker-dependent tests
skipped without a test broker. Failure exhaustion was tested locally, not induced
against the production Hyundai account.

Rollback: restore the preceding startup-only image (`e77a6032…`), preserving
credentials, port binding and persistent volume. Vehicle status and controls
remain pending.

## Cached vehicle status and formatted JSON — 2026-10-07

The bridge reads each discovered vehicle's cached status immediately after startup
discovery, then every ten minutes after a successful read. No vehicle wake or remote
control endpoint is called. Discovery retains its five-attempt startup-only policy.
Status failures preserve the last state and back off per vehicle; HTTP 429 delays
all vehicles for the account. Observed state is published retained using the existing
v1 contract, with read-only capabilities inferred from actual non-null fields.

```text
registry.local/hyundai-bridge:20261007-status-json
registry.local/hyundai-bridge@sha256:131f70070711322d35eaa0ee2c97ffefd5cf1c2668d9d48136c0c29e0f0a788a
```

Deployed through Arcane by changing only this project's image. Final startup was
18:38:16 UTC. The running image digest was verified in the container overview.
Discovery, CCS token exchange and stored-status retrieval all returned HTTP 200;
one IONIQ 9 was found, MQTT was connected and no failures were registered.
The next status read was scheduled for 18:48:16 UTC, with no further discovery due.
Credentials, port binding and the persistent session volume were preserved.

The dashboard shows the latest successful response as indented, scrollable JSON,
with identifiers, credentials and location masked before diagnostic storage. Browser
verification confirmed the real IONIQ 9 response and preserved washer-fluid
data. Repeated dashboard updates made no extra Hyundai requests. Raw battery SoC
was 80.5%; the integer v1 state contract reports 81%. Range was 408 km, odometer
112.4 km, doors locked, charging/plugged-in false and AC/DC charge limits 80%.
The cached vehicle timestamp was 16:53:13 UTC; fetching it does not make it current.

Before the JSON enhancement, a read-only production MQTT subscription verified the
retained manifest, normalized state and availability with empty command capabilities.
Local validation passed 80 .NET tests with a disposable broker and 51 HA tests,
including the .NET/MQTT/HA path. After the diagnostic enhancement, 79 .NET tests
passed (three environment-dependent checks skipped without the broker/HA companion);
the four diagnostic tests passed again after correcting identifier masking.
The production HA custom integration and remote commands are not deployed or verified.
See [status research](vehicle-status-research.md) for the adapter evidence and limitations.

Rollback: restore the preceding cached-status image below, preserving configuration
and storage, then redeploy only this project. It retains ten-minute cached polling
but predates the formatted response panel.

```text
registry.local/hyundai-bridge@sha256:11a7d6bdc039a8e7a3eb2cca73eea7f10091db244ef2c452c866bddcd74e0bbf
```

## Current release: auxiliary battery and openings — 2026-10-07

The user requested the 12-V battery level, four door openings, trunk and hood.
Seven optional normalized v1 fields are now published and supported by native HA
sensor/binary-sensor descriptions, with stable VIN-based identifiers. Unsupported
values remain null; this adds no Hyundai calls or commands.

Published and deployed image:

```text
registry.local/hyundai-bridge:20261007-battery-openings
registry.local/hyundai-bridge@sha256:15edd6f4662a09cffe3401fa08c5a8a13dc31fa3815eabf2b399e5d0a6956c53
```

Only this project's image changed through Arcane. Startup at 18:47:00 UTC, one
vehicle found, discovery/CCS exchange/stored-status all HTTP 200, no request failures
and connected MQTT. Next cached status was scheduled for 18:57:01 UTC.
A temporary read-only MQTT observer verified retained manifest capabilities and
state: auxiliaryBatteryPercent 83 and all six opening booleans false. Commands
remain empty. The observer was removed and its file-transfer server stopped.

Local validation: 81 .NET tests passed (three broker/HA-companion checks skipped);
58 HA tests passed (two optional real-broker checks skipped). New tests cover
individual opening mapping, unknown/sentinel values, serialized normalized data,
contract validation and native HA device classes/state/unknown values.
The production HA component itself has not been installed or upgraded by this step.

Rollback: restore the preceding JSON-status image digest (131f7007…), preserving
credentials, port mapping and persistent volume, then redeploy only this project.

## Install on the Docker host

Copy the repository's `compose.yaml` into the stack directory. Create an owner-only `.env` (0600) with the existing MQTT broker connection and Hyundai credentials, following `.env.example`. Set:

```text
HYUNDAI_BRIDGE_IMAGE=registry.local/hyundai-bridge@sha256:ab019dd866b68035cdb7b79c17585f4716c4c1b9fa9026f3b2bd762c06ef8395
BRIDGE_ID=home
```

Verify that this bridge ID is unused on the production broker before starting. Use a broker address reachable from the container, or attach the service to the broker's existing Docker network. Credential values must stay outside Git and logs. The image supports `_FILE` credentials when mounted secret files are preferred; see [configuration](bridge-service.md).

Pull the published image; do not build on the Docker VM:

```sh
cd /opt/ha-bridges/hyundai-bridge
sudo docker compose config --quiet
sudo docker compose pull hyundai-bridge
sudo docker compose up -d --no-build hyundai-bridge
sudo docker compose ps
```

The named volume stores private session tokens and the command journal. The example Compose exposes the status page on loopback port 8076; use the Docker host's LAN address instead for home-network access. Do not run another bridge process against the same data directory or MQTT bridge ID.

## Verify before recording deployment as complete

Check that the container stays running without a restart loop, uses the published amd64 image/.NET 11 RC runtime, and runs as UID 1654. Verify owner-only storage and read-only root filesystem. Structured logs must show MQTT connectivity and real Hyundai discovery. Verify retained bridge availability and manifest on the configured broker. An empty vehicle list is expected until the car is linked and is not proof of a vehicle connection.

For rollback of this first installation, stop only this service:

```sh
sudo docker compose stop hyundai-bridge
```

Keep the volume and secret configuration. Do not remove volumes or change unrelated services. HA custom integration installation is a separate deployment step; its existing source is `custom_components/hyundai_bridge`.

## Charge status and source timestamp deployment — 2026-10-07

Image `registry.local/hyundai-bridge:20261007-charge-status`, pinned as
`registry.local/hyundai-bridge@sha256:9c56d106ac65feee8b4a2d1ce652284b6479e572bdee21f9b950ce3963a0e401`,
was deployed through the existing Arcane project, preserving credentials, volume,
read-only filesystem and LAN port. The container started at 19:21:50 UTC and
retrieved stored status at 19:21:51 UTC: one vehicle, MQTT connected, API reachable,
zero failures, stored session reused with zero login/renewal requests. Discovery
is finished (`nextPollAt=null`), next cached state read is 19:31:51 UTC.

A temporary MQTT-only observer verified retained state/manifest/availability from
the production broker. Battery 80%, auxiliary battery 81%, current range 406 km,
charge port closed, sunroof closed, charging power 0 kW and remaining time 0 minutes.
Source observation time 18:01:24 UTC and bridge retrieval time 19:21:51 UTC are
separate. Manifest advertises these five additional native HA fields, commands
remain empty and data freshness remains unknown. No vehicle control/wake command
was sent. The observer was removed and its transfer server stopped.

Validation: 99 .NET tests passed with the disposable broker (one HA-companion
check skipped in that run), 65 HA tests passed, and both optional real-broker/HA
pipeline tests passed separately. Python lint and focused diff checks passed.
The HA component version is 0.3.0; download/update through HACS and restart HA.
The new native entity mapping is tested with HA's actual platforms and registries,
but the production HA component was not upgraded or inspected in this step.
Positive charging values remain to be verified while the real vehicle is charging.

Rollback: restore the preceding `15edd6f4…` image digest and redeploy only this
project, preserving its data volume and secret configuration.

## Driving measurements deployment — 2026-10-08

Published `registry.local/hyundai-bridge:20261008-driving-status`, pinned to
`sha256:fed15332e21e9a609d027cc2b9af9e3f0f9c0a61c7cc506eede12ac9b6fefb8a`,
and redeployed only the existing Hyundai Arcane project. Container
`fc95de3bf9f7efbfa6c30b2d28d03c35dbb18c718e9cfce02a38423f83282bd2` started at
06:56:32 UTC. Its stored session was reused without login or renewal; one vehicle,
MQTT connected, API reachable, zero request failures. Discovery is finished,
next cached status read is 07:06:33 UTC, ten minutes after retrieval.

A temporary MQTT-only observer verified retained normalized state, metadata and
availability. Tire pressures are 3.0/3.0/3.0/2.9 bar, low-pressure warning false,
cabin fan off, battery min/max temperatures 10/10 °C, remaining battery energy
75.78 kWh, and all four side windows closed. These thirteen newly mapped fields
are advertised. Existing climate target is currently null/OFF and therefore not
advertised after this restart; the new read-only target sensor will appear on a
supported numerical observation. No command capabilities were enabled.

Validation: 107 .NET tests passed (three optional broker/HA checks skipped), 79 HA
tests passed (two optional broker checks skipped), Python lint and diff checks
passed. These tests cover real HA platform classes/registries with synthetic MQTT
state, mapping/scaling, nullable values, serialization and contract validation.
Production retained MQTT data was inspected, but production HA was not upgraded
or read back in this step. HA component version 0.4.0 is available from GitHub;
update via HACS and restart HA to load the added entities.

Credentials, persistent volume, host port and security settings were preserved.
No wake/control call or extra status endpoint was added. The temporary observer
was removed and transfer server stopped. Rollback restores the previous
`9c56d106…` image digest and redeploys only this project with its existing volume.

## Remote climate status and fan level deployment — 2026-10-08

Source commit `31e720f`, image `registry.local/hyundai-bridge:20261008-hvac-status`,
pinned to `sha256:b9065c3c9cb54b8818ae534cc11ba39d19266106a597c63db33fd91124cd7c71`.
Only the existing Hyundai Arcane project's image was changed. Container
`6c0ab5938997ffa8e0081a76403e54f3fd2010c76f47e3eb6b50164a9075c017` started at
09:15:21 UTC. One vehicle, API reachable, MQTT connected and zero request failures;
the stored session was reused without login or renewal. Discovery is finished,
and the next cached state read is 09:25:22 UTC, ten minutes after retrieval.

A temporary MQTT-only observer verified retained state and manifest with the new
`isClimateOn` and `cabinFanSpeedLevel` fields. The latest cached observation reports
remote climate false, fan level 4, fan activity true and target temperature 21 °C.
These remain independent: fan activity is not proof of remote climate activation.
The earlier user-started remote climate observation showed true, level 5 and
24 °C; see the status research note. Command capabilities remain empty, with no
wake or vehicle-control call. The observer was removed and transfer server stopped.

Validation: 112 .NET tests passed (three optional broker/HA checks skipped),
84 HA tests passed (two optional broker checks skipped), lint and diff checks
passed. HA component version 0.5.0 adds a native read-only remote-climate binary
sensor and unitless fan-level sensor. The target-temperature sensor already exists.
Production HA was not upgraded or inspected; update through HACS and restart HA.

Credentials, persistent volume, port binding and security settings were preserved.
Rollback restores the preceding `fed15332…` digest and redeploys this project.

## Requested remote command deployment — 2026-10-08

Source `785d646`, image `registry.local/hyundai-bridge:20261008-remote-commands`,
pinned to `sha256:ab019dd866b68035cdb7b79c17585f4716c4c1b9fa9026f3b2bd762c06ef8395`.
Container `760e512c2df0735ffc7494134102a1e7bcad453a7cdd320ad8c04629ff317279`
started at 11:17:09 UTC. One vehicle, API reachable, connected MQTT, zero request
failures and the stored session reused without login/renewal. The next ordinary
cached read is 11:27:09 UTC; startup discovery is finished. Only this project's
image and PIN environment mapping changed; credentials, storage, port binding
and security options were preserved.

At the user's request, an empty `HYUNDAI_PIN` variable and its Compose mapping
were added in Arcane. The PIN value is not known or configured. Therefore the
production manifest currently advertises only the explicit `refresh` command.
PIN-authenticated climate start/stop, defrost preset and charging start/stop
are implemented but remain disabled until the user fills in the PIN and redeploys.
Lock/unlock and charge-limit writes remain disabled.

A read-only temporary observer verified retained production state/manifest and
availability. No physical command or wake was sent during this deployment; this
is not a live command acceptance test. The observer was removed and its transfer
server stopped. Live PIN authentication and command result verification remain
pending, and charging needs a connected charger for a meaningful acceptance test.

Validation: 128 .NET tests passed plus three added capability cases passed after
the final metadata change; three optional broker/HA companion tests were skipped.
84 native HA tests passed with two optional broker tests skipped; lint and diff
checks passed. Tests cover requested HTTP bodies/headers, acceptance versus
completion, failures/unknown results, advanced refresh timestamps, PIN rejection
and reuse, cancellation, rate-limit cooldown and exclusion of unrequested controls.
HA version 0.6.0 is published. Its climate/button command paths already existed;
production HA was not inspected or updated in this deployment.

Rollback: restore the preceding `b9065c3c…` image digest and redeploy only this
project, preserving the volume. The optional PIN mapping is harmless to that
version. Keep the PIN and other credentials outside Git and diagnostic output.

## PIN activation — 2026-10-08

The user saved `HYUNDAI_PIN` in Arcane. Its presence and Compose mapping were
verified without exposing the value, then only the Hyundai project was redeployed
with the same `ab019dd8…` image digest. Container
`a32779b3bb962af8ee960948bd8e4a7a92699c08d867257fff9b357d2e6275c6` started at
11:23:22 UTC. API reachable, MQTT connected, one vehicle and zero request failures;
the stored session was reused with no login or renewal. Startup discovery is
finished and the next cached state read is 11:33:23 UTC.

A read-only MQTT observer verified the retained manifest now advertises `refresh`,
`climate/start`, `climate/stop`, `charging/start` and `charging/stop`. Climate
metadata advertises 17–27 °C, a 0.5 °C step and defrost support. Retained state
and availability were also received. The observer was removed and its temporary
transfer server stopped.

This verifies configuration and command advertisement, not acceptance of the
PIN by Hyundai. No physical control or wake request was sent. Live PIN
authentication and command completion remain unverified; production HA was not
inspected or updated during this activation.

## EU fingerprint authentication and cookie separation — 2026-10-16

Code `e8acac2` (includes `21a4aa0`), linux/amd64 image
`registry.local/hyundai-bridge:20261016-auth-e8acac2`, deployed by digest
`sha256:cfac289cef9361edb0c5946518e3da2651ced113a56423073aa47e4ad4deefef`.
The EU auth gate introduced on October 14 rejected the old exchange and
refresh routes with HTTP 400. Auth requests now use the signed `/auth/`
endpoints. IDP login retains cookies; CCI/GSPA have a separate cookieless
transport with explicit credentials, preventing the first discovery failure
observed immediately after login with a shared cookie jar.

90 targeted synthetic tests passed: authentication, token persistence/renewal,
independent fingerprint vector/body signing, separate transports, cached state
and existing vehicle-command behavior. Docker release build passed.

Real Hyundai verification at 12:50 UTC:

- Fresh password login, CCI exchange, discovery, CCS exchange and stored status
  succeeded in one startup; one linked vehicle, MQTT connected.
- A controlled renewal test expired only local expiry metadata while stopped,
  preserving the actual token set. Refresh returned HTTP 200, followed by HTTP
  200 discovery, CCS exchange and stored status. Statistics showed one renewal
  and zero password logins. The renewed session was persisted with owner 1654
  and mode 0600; its server-provided expiry was restored by the successful refresh.
- Home Assistant `sensor.ioniq_9_battery` read 53 and updated at 12:50:28 UTC.
- No wake or physical vehicle-control command was issued for verification.

Existing credentials, port, command journal and persistent volume were kept.
Private session backups remain in `/data`; do not copy them into this repository.
Compose backup: `/opt/ha-bridges/hyundai-bridge/compose.yaml.before-auth-20261016`.
The old image cannot satisfy the new upstream auth gate; reverting it does not
restore authentication. No tokens or authentication response bodies are recorded.

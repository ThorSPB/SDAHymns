# update-beacon: new SDAHymns releases reach running apps in seconds (D17)

Running apps keep one Server-Sent Events stream open to `https://thorsp.net/sdahymns/updates/`; the
release workflow's last job (`notify-apps`) POSTs the new version once the Windows feed is uploaded, and
every connected app hears it at once and asks Velopack (GitHub) for the update. No app polls on a timer;
a dropped stream reconnects after 5 s, growing to 5 min while the Pi is unreachable.

| Path | What |
|---|---|
| `GET /` | the event stream: `event: version`, `data: {"version":"0.18.0"}` on connect and on every release; `: ping` every 25 s |
| `GET /latest` | `{"version":"0.18.0"}`: the app's startup check (capped at 1.2 s) |
| `POST /notify` | `{"version":"x.y.z"}` with `Authorization: Bearer $BEACON_TOKEN`: the release workflow |

Each announcement is repeated after 1 and 5 minutes, unless a newer one has come: GitHub can list a release before its
files, and an app that asked too early would not ask again (D41). An app that already has the version ignores it.

- Service: `sdahymns-beacon.service` (copy of `sdahymns-beacon.service` here into `/etc/systemd/system/`),
  stdlib Python, unix socket `/run/sdahymns-beacon/beacon.sock` (thorsp:www-data 0660), nginx location
  `^~ /sdahymns/updates/` in the thorsp.net server block (buffering off, 1 h read timeout).
- State: `~/.local/state/sdahymns-beacon/latest.json`; on a first start it asks GitHub for the latest tag.
- Token: `~/.config/sdahymns/beacon.env` = repo secret `SDAHYMNS_BEACON_TOKEN` (rotate together; see the
  Pi's credential registry). piguard: `sdahymns-beacon` in `services.json`.
- Test: `curl -sN https://thorsp.net/sdahymns/updates/` shows the current version; a notify shows up in it.

## Channels (D22)

`GET /?channel=dev` and `GET /latest?channel=dev` are the developer channel. A dev app is told about the
newer of the latest dev build and the latest stable release. Apps without the parameter (all versions
before 0.22) are stable.

`POST /notify` takes `"channel": "dev"` for a dev build, which goes to dev apps only. A stable release
(no channel) goes to everyone.

The state file keeps `version` (stable) and `dev`.

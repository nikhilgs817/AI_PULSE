# Upgrading several computers from an older version

Notes for versions before 8. For newer ones, [update the hub first, then the Host Agents](../INSTALL.md#update).

## Upgrading a fleet to 5.0

Take a verified backup, then update all dashboards, the Hub and each Host Agent, in that order. A 5.0 Host Agent sends log lines that an older Hub or dashboard rejects. A 5.0 dashboard works with an older Hub, but investigations then use only its local copy and cover one host.

## Upgrading a fleet to 7.0

Update dashboards, then the Hub. Host Agents from 5.0 need no change. The new phone view needs a 7.0 Hub. Existing layouts are kept.

## Upgrading a fleet to 7.1

Update dashboards, then the Hub, then Host Agents. Older parts keep working together, but restoring a Hub backup needs a 7.1 Host Agent to fill the gap.

## Upgrading a fleet to 7.0.2

Update dashboards, then the Hub. Host Agents from 5.0 need no change. The Hub then keeps up to 4 GiB of backups per host, so check its free space.

## Upgrading a fleet to 7.0.1

Update dashboards, then the Hub. Host Agents from 5.0 need no change. The Hub then reports its own backups.

## Upgrading a fleet to 6.0

Take a verified backup, then update all dashboards and the Hub. Host Agents from 5.0 need no change. Custom rules keep running in the dashboard until the Hub runs 6.0, then move there with their channels. The previous copy stays as `alerting.json.moved`.

## Upgrading a fleet to 4.0

Keep the original pairing files and take a verified backup before upgrading. Update all dashboards first, then the Hub, then each Host Agent. The new operation event requires a 4.0 Hub and reader. A 3.x Hub can reject uploads containing it. Installing the desktop alone leaves the separate services untouched. Follow the [service upgrade instructions](../CENTRAL-MONITORING.md#services-upgrades-and-removal) and reuse each existing configuration. Check **All hosts** for Live status and **Alerts** for collector heartbeats and recent incidents. Confirm the queue drains on each host. Existing records remain available. New event types start when their collectors upgrade.

For standalone installations, update the desktop and keep the same data directory. See the [4.0 guide](../monitoring-releases.md).

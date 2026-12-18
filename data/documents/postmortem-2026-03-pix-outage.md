# Postmortem: PIX outage at partner acquirer (South region)

## Summary

Between March 9 and March 20, 2026, PIX payments for merchants in the South region failed intermittently because our partner acquirer for that region, PagSul, had a capacity problem in their PIX gateway. About 80% of PIX attempts in the South returned timeouts. Card and boleto payments were not affected.

## Impact

South region revenue fell sharply during the incident because PIX is the preferred payment method of our South merchants. Support received a spike of tickets in the Payments category, mostly merchants asking why customers could not pay at checkout.

## Root cause

PagSul's PIX gateway reached its connection limit after a traffic increase from a large retail client. Our integration had no automatic failover to a secondary acquirer for PIX.

## Action items

- Implement automatic PIX failover to a secondary acquirer (owner: Payments Platform team, due April 30).
- Add an alert when the PIX success rate of any region drops below 95% for 10 minutes.
- Offer a 10% fee discount in April to affected South merchants as a goodwill gesture.

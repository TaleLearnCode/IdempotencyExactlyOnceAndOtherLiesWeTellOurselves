![Idempotency, Exactly-Once, and Other Lies We Tell Ourselves](thumbnail.png)

![Status: Active](https://img.shields.io/badge/Status-Active-brightgreen) 🗣️Talk 🗣️Workshop 🟢 Intermediate

## Abstract

Distributed systems can mislead consumers. Despite claims of “exactly-once delivery,” “guaranteed processing,” and “idempotent handlers,” those guarantees can vanish when a region fails over, a consumer crashes during a write operation, or an operator selects “retry.” This session shows what really happens when systems move beyond the bounds of order and control.

We will break several common misconceptions teams have about systems. We will show why certain failures are always partially or wholly processed and give a stress-tested classification of idempotency. We will show how to design workflows that stay correct when messages replay, prevent corruption when state changes collide, and allow safe recovery after the system has already failed.

We will take a real system through duplicate-event chaos and then rebuild it using the frameworks we demonstrate, showing that failure can be survived with design that meets reality. Attendees will take away a mental model for realistic architectures that make distributed systems durable, debuggable, and honest.

> **90-Minute Hands-On Workshop**
>
> As a 90-minute workshop, we go beyond demonstrations with hands-on exercises. Attendees will work through duplicate-message and failure scenarios, apply the idempotency patterns introduced in the session, and see how their designs behave when happy-path assumptions break down.

 ![Distributed Systems](https://img.shields.io/badge/Tag-Distributed%20Systems-blue) ![Event-Driven Architecture](https://img.shields.io/badge/Tag-Event%20Driven%20Architecture-blue) ![Idempotency](https://img.shields.io/badge/Tag-Idempotency-blue) ![Messaging](https://img.shields.io/badge/Tag-Messaging-blue) ![Reliability](https://img.shields.io/badge/Tag-Reliability-blue) ![Resilience](https://img.shields.io/badge/Tag-Resilience-blue) ![Software Architecture](https://img.shields.io/badge/Tag-Software%20Architecture-blue) ![Fault Tolerance](https://img.shields.io/badge/Tag-Fault%20Tolerance-blue)

## Learning Objectives
- **Explain why “exactly-once” processing guarantees break down in real distributed systems** and identify where retries, crashes, failovers, and partial processing can introduce duplicates or inconsistent state.
- **Apply appropriate idempotency patterns to message-driven workflows** so that duplicate delivery, replay, and concurrent state changes do not corrupt system state or produce unintended side effects.
- **Design recovery strategies for partially processed operations** that allow systems to safely resume, replay, or reconcile work after failures have already occurred.

## Presentations

| Event | Location | Date | Time | Room | Downloads |
|-------|:--------:|-----:|-----:|-----:|----------:|
| [Build Stuff 2026](https://buildstuff.events) | Vilnius, Lithuania | 2026-12-04 | 1430 EET | Zeta 2 | |
| [CodeMash Great Lakes 2026](https://events.codemash.org/2027CodeMashConference#/agenda?day=4&lang=en&sessionId=76186000010870431&viewMode=2) | Sandusky, OH | 2027-01-15 | 1100 EST | Cypress | Available Afterwards |

## Resources
No additional resources are available for this presentation.

Email [chadgreen@chadgreen.com](mailto:chadgreen@chadgreen.com?subject=Presentation%20Request:%20Presentation%20Title) to have Chad present this session at your event.
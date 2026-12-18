// SPDX-License-Identifier: AGPL-3.0-or-later
#include "gestures.h"


static int validKey(unsigned key) { return key < KG_KEYS && (key & 255) != 0 && (key & 255) != 255; }

int KgValid(const KgRule *r)
{
    if (!validKey(r->input) || r->layer >= KG_LAYERS || r->mode > KgTapHold ||
        r->padding || r->reserved || r->tapCount > KG_ACTION || r->holdCount > KG_ACTION)
        return 0;
    for (unsigned i = 0; i < KG_ACTION; ++i) {
        if (i < r->tapCount ? !validKey(r->tap[i]) : r->tap[i] != 0) return 0;
        if (i < r->holdCount ? !validKey(r->hold[i]) : r->hold[i] != 0) return 0;
    }
    if (r->mode == KgTapHold)
        return r->tapCount && r->holdCount && !r->target &&
               r->thresholdMs >= 150 && r->thresholdMs <= 1500;
    if (r->thresholdMs || r->holdCount) return 0;
    if (r->mode == KgLayer) return r->target && r->target < KG_LAYERS && !r->tapCount;
    if (r->target) return 0;
    if (r->mode == KgNative) return !r->tapCount;
    if (r->mode == KgRemap) return r->tapCount == 1;
    return r->tapCount > 0;
}

static void append(KgState *s, KgList *list, KgU16 key)
{
    KgLink *link = &s->pressed[key].link;
    link->next = 0;
    link->prev = list->last;
    if (list->last) s->pressed[list->last].link.next = key;
    else list->first = key;
    list->last = key;
}

static void unlinkKey(KgState *s, KgList *list, unsigned key)
{
    KgLink link = s->pressed[key].link;
    if (link.prev) s->pressed[link.prev].link.next = link.next;
    else list->first = link.next;
    if (link.next) s->pressed[link.next].link.prev = link.prev;
    else list->last = link.prev;
}

static void emit(KgState *s, KgPacket packet)
{
    s->queue[(s->head + s->count) % KG_CAPACITY] = packet;
    ++s->count;
}

static void sendKey(KgState *s, KgPacket templatePacket, unsigned key, int up, int repeat, int native)
{
    KgU16 *held = &s->owners[key];
    if (up) {
        if (*held && --*held) return;
    } else if (!repeat && (*held)++ != 0) {
        return;
    }
    if (!native) {
        templatePacket.scan = (KgU16)(key & 255);
        templatePacket.flags = (KgU16)((key & 256 ? KG_E0 : 0) | (up ? KG_BREAK : 0));
    }
    emit(s, templatePacket);
}

static void pulse(KgState *s, KgPacket packet, const KgU16 *keys, unsigned length)
{
    for (unsigned i = 0; i < length; ++i) sendKey(s, packet, keys[i], 0, 0, 0);
    while (length) sendKey(s, packet, keys[--length], 1, 0, 0);
}

static void resolve(KgState *s, unsigned key, int isLong)
{
    KgPressed *p = &s->pressed[key];
    unlinkKey(s, &s->waiting, key);
    p->pending = 0;
    if (isLong) pulse(s, p->original, p->rule.hold, p->rule.holdCount);
    else pulse(s, p->original, p->rule.tap, p->rule.tapCount);
}

static int room(const KgState *s) { return KG_CAPACITY - s->count >= 2 * KG_ACTION; }

// Process deadlines first, breaking ties by original press order.
static unsigned earliest(const KgState *s)
{
    unsigned first = s->waiting.first;
    for (unsigned k = first; k; k = s->pressed[k].link.next)
        if (s->pressed[k].deadline < s->pressed[first].deadline) first = k;
    return first;
}

KgTime KgDeadline(const KgState *s)
{
    unsigned key = earliest(s);
    return key ? s->pressed[key].deadline : 0;
}

void KgAdvance(KgState *s, KgTime nowMs)
{
    while (s->waiting.first && room(s)) {
        unsigned key = earliest(s);
        if (s->pressed[key].deadline > nowMs) break;
        resolve(s, key, 1);
    }
}

static int modifier(unsigned k)
{
    return k == 0x2a || k == 0x36 || k == 0x1d || k == 0x11d ||
           k == 0x38 || k == 0x138 || k == 0x15b || k == 0x15c;
}

int KgInput(KgState *s, KgLookup lookup, void *context, const KgPacket *packet, KgTime nowMs)
{
    unsigned key = packet->scan | ((packet->flags & KG_E0) ? 256u : 0u);
    int up = (packet->flags & KG_BREAK) != 0;
    KgAdvance(s, nowMs);
    if (!room(s)) return 0;
    if (!packet->scan || packet->scan >= 255 || (packet->flags & KG_E1)) {
        emit(s, *packet);
        return 1;
    }
    KgPressed *p = &s->pressed[key];
    int repeat = p->down && !up;
    if (!up && !repeat) {
        while (!modifier(key) && s->waiting.first) {
            resolve(s, s->waiting.first, 0);
            if (!room(s)) return 0;
        }
        unsigned layer = s->layers.last ? s->pressed[s->layers.last].rule.target : 0;
        lookup(context, layer, key, &p->rule);
        p->original = *packet;
        p->down = 1;
        ++s->down;
    } else if (up && !p->down) {
        // Ignore unmatched synthetic releases for chords and use the resolved native/remap
        // rule for a device which connected with a physical key already down.
        KgRule rule;
        lookup(context, 0, key, &rule);
        if (rule.mode == KgNative && !s->owners[key]) emit(s, *packet);
        if (rule.mode == KgRemap && !s->owners[rule.tap[0]])
            sendKey(s, *packet, rule.tap[0], 1, 0, 0);
        return 1;
    }

    switch (p->rule.mode) {
    case KgNative:
    case KgRemap: {
        int native = p->rule.mode == KgNative;
        sendKey(s, *packet, native ? key : p->rule.tap[0], up, repeat, native);
        break;
    }
    case KgChord:
        if (!up && !repeat) pulse(s, *packet, p->rule.tap, p->rule.tapCount);
        break;
    case KgLayer:
        if (up) unlinkKey(s, &s->layers, key);
        else if (!repeat) append(s, &s->layers, (KgU16)key);
        break;
    case KgTapHold:
        if (up && p->pending) resolve(s, key, 0);
        if (!up && !repeat) {
            p->pending = 1;
            p->deadline = nowMs + p->rule.thresholdMs;
            append(s, &s->waiting, (KgU16)key);
        }
        break;
    }
    if (up) {
        KgPressed cleared = {0};
        *p = cleared;
        --s->down;
    }
    return 1;
}

unsigned KgPeek(const KgState *s, KgPacket *out, unsigned max)
{
    unsigned n = s->count < max ? s->count : max;
    for (unsigned i = 0; i < n; ++i) out[i] = s->queue[(s->head + i) % KG_CAPACITY];
    return n;
}

void KgConsume(KgState *s, unsigned count)
{
    s->head = (s->head + count) % KG_CAPACITY;
    s->count -= count;
}

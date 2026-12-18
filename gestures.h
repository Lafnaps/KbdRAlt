// SPDX-License-Identifier: AGPL-3.0-or-later
#pragma once
typedef unsigned char KgU8;
typedef unsigned short KgU16;
typedef unsigned int KgU32;
typedef unsigned long long KgTime;

#define KG_KEYS 512
#define KG_LAYERS 16
#define KG_ACTION 8
#define KG_CAPACITY 128
#define KG_BREAK 1
#define KG_E0 2
#define KG_E1 4
enum KgMode { KgChord, KgRemap, KgNative, KgLayer, KgTapHold };

// Wire and native layout. A key is set-1 scan | (E0 ? 256 : 0).
typedef struct {
    KgU16 input;
    KgU8 layer, mode, target, tapCount, holdCount, reserved;
    KgU16 thresholdMs, padding;
    KgU16 tap[KG_ACTION], hold[KG_ACTION];
} KgRule;
typedef struct {
    KgU16 unit, scan, flags, reserved;
    KgU32 extra;
} KgPacket;
typedef struct {
    KgU16 next, prev;
} KgLink;
typedef struct {
    KgRule rule;
    KgPacket original;
    KgTime deadline;
    KgLink link;
    KgU8 down, pending;
} KgPressed;
typedef struct {
    KgU16 first, last;
} KgList;
typedef struct {
    KgPressed pressed[KG_KEYS];
    KgU16 owners[KG_KEYS];
    KgList layers, waiting;
    KgPacket queue[KG_CAPACITY];
    unsigned head, count, down;
} KgState;

typedef void (*KgLookup)(void *context, unsigned layer, unsigned input, KgRule *out);
int KgValid(const KgRule *rule);
int KgInput(KgState *s, KgLookup lookup, void *context, const KgPacket *input, KgTime nowMs);
void KgAdvance(KgState *s, KgTime nowMs);
KgTime KgDeadline(const KgState *s);
unsigned KgPeek(const KgState *s, KgPacket *out, unsigned max);
void KgConsume(KgState *s, unsigned count);

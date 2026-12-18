// SPDX-License-Identifier: AGPL-3.0-or-later
// Build with: cl /W4 /WX tests\GestureTests.c gestures.c /Fe:check-gestures.exe
#include "../gestures.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static unsigned checks;
#define CHECK(test) do { ++checks; if (!(test)) { fprintf(stderr,"FAIL line %d: %s\n",__LINE__,#test); exit(1); } } while (0)
static KgState a,b;
static KgRule rules[32];
static unsigned length;
static KgRule *add(unsigned layer,unsigned key,enum KgMode mode)
{
    KgRule *r=&rules[length++];
    r->layer=(KgU8)layer;r->input=(KgU16)key;r->mode=(KgU8)mode;
    return r;
}
static void lookup(void *ctx,unsigned layer,unsigned key,KgRule *out)
{
    (void)ctx;
    for (int l=(int)layer; l>=0; l=l?0:-1) for(unsigned i=0;i<length;i++)
        if (rules[i].layer==l && rules[i].input==key) { *out=rules[i];return; }
    memset(out,0,sizeof *out);out->mode=KgNative;
}
static int input(KgState *s,unsigned key,int up,KgTime now)
{
    KgPacket p={3,(KgU16)(key&255),(KgU16)((key&256?2:0)|(up?1:0)),0,0x456};
    return KgInput(s,lookup,NULL,&p,now);
}
static void expect(KgState *s,const int *want,unsigned n)
{
    KgPacket out[KG_CAPACITY];unsigned got=KgPeek(s,out,KG_CAPACITY);
    CHECK(got==n);
    for (unsigned i=0;i<n;i++) {
        int k=out[i].scan+(out[i].flags&KG_E0?256:0);
        CHECK((out[i].flags&KG_BREAK?-k:k)==want[i]);CHECK(out[i].unit==3 && out[i].extra==0x456);
    }
    KgConsume(s,got);
}
static void train(void)
{
    KgRule *r=add(0,0x3a,KgTapHold);r->tapCount=r->holdCount=1;r->tap[0]=0x29;r->hold[0]=0x3a;r->thresholdMs=450;
    r=add(0,0x57,KgLayer);r->target=1;r=add(0,0x58,KgLayer);r->target=2;
    r=add(1,0x24,KgRemap);r->tapCount=1;r->tap[0]=0x14b;
    r=add(2,0x24,KgRemap);r->tapCount=1;r->tap[0]=0x14d;
    r=add(0,0x138,KgChord);r->tapCount=2;r->tap[0]=0x38;r->tap[1]=0x2a;
    r=add(0,0x41,KgTapHold);r->tapCount=r->holdCount=2;r->tap[0]=0x1d;r->tap[1]=0x2e;
    r->hold[0]=0x1d;r->hold[1]=0x2f;r->thresholdMs=150;
    r=add(0,0x42,KgRemap);r->tapCount=1;r->tap[0]=0x1d;
    r=add(0,0x43,KgChord);r->tapCount=3;r->tap[0]=0x1d;r->tap[1]=0x2a;r->tap[2]=0x1f;
    for(unsigned i=0;i<length;i++)CHECK(KgValid(&rules[i]));
    KgRule bad=rules[0];bad.thresholdMs=100;CHECK(!KgValid(&bad));bad=rules[0];bad.input=256;CHECK(!KgValid(&bad));
}
int main(void)
{
    train();
    int yo[]={0x29,-0x29},caps[]={0x3a,-0x3a},left[]={0x14b,-0x14b},right[]={0x14d,-0x14d};
    input(&a,0x3a,0,0);CHECK(KgDeadline(&a)==450);KgAdvance(&a,449);expect(&a,NULL,0);
    input(&a,0x3a,1,449);expect(&a,yo,2);CHECK(!KgDeadline(&a));
    input(&a,0x3a,0,2000);KgAdvance(&a,2450);expect(&a,caps,2);
    input(&a,0x3a,0,3000);input(&a,0x3a,1,3100);expect(&a,NULL,0);
    input(&a,0x3a,0,4000);input(&a,0x3a,1,4451);expect(&a,caps,2);
    input(&a,0x3a,0,5000);input(&a,0x24,0,5020);input(&a,0x3a,1,5030);input(&a,0x24,1,5040);
    int typing[]={0x29,-0x29,0x24,-0x24};expect(&a,typing,4);
    input(&a,0x57,0,6000);input(&a,0x24,0,6001);
    input(&b,0x24,0,6002);input(&b,0x24,1,6003);int normal[]={0x24,-0x24};expect(&b,normal,2);
    input(&a,0x57,1,6004);input(&a,0x24,1,6005);expect(&a,left,2);
    input(&a,0x57,0,7000);input(&a,0x58,0,7001);input(&a,0x24,0,7002);input(&a,0x24,1,7003);expect(&a,right,2);
    input(&a,0x58,1,7004);input(&a,0x24,0,7005);input(&a,0x24,1,7006);input(&a,0x57,1,7007);expect(&a,left,2);
    input(&a,0x57,0,7100);input(&a,0x58,0,7101);input(&a,0x57,1,7102);input(&a,0x24,0,7103);input(&a,0x58,1,7104);input(&a,0x24,1,7105);expect(&a,right,2);
    // RAlt must finish the whole chord before the next key, even while held.
    int chord[]={0x38,0x2a,-0x2a,-0x38};
    input(&a,0x138,0,8000);expect(&a,chord,4);
    input(&a,0x138,0,8001);expect(&a,NULL,0);
    input(&a,0x24,0,8002);input(&a,0x24,1,8003);expect(&a,normal,2);
    input(&a,0x138,1,8004);input(&a,0x138,1,8005);expect(&a,NULL,0);
    input(&a,0x138,0,8006);expect(&a,chord,4);
    input(&a,0x138,1,8007);expect(&a,NULL,0);
    // F9 -> Ctrl+Shift+S with Ctrl already held. Only its owner releases Ctrl.
    input(&a,0x1d,0,8010);input(&a,0x43,0,8011);
    int save[]={0x1d,0x2a,0x1f,-0x1f,-0x2a};expect(&a,save,5);
    input(&a,0x43,0,8012);input(&a,0x43,1,8013);expect(&a,NULL,0);
    input(&a,0x1d,1,8014);int releaseCtrl[]={-0x1d};expect(&a,releaseCtrl,1);
    input(&a,0x41,0,8100);input(&a,0x41,1,8150);int copy[]={0x1d,0x2e,-0x2e,-0x1d};expect(&a,copy,4);
    input(&a,0x41,0,9000);KgAdvance(&a,9150);input(&a,0x41,1,9230);int paste[]={0x1d,0x2f,-0x2f,-0x1d};expect(&a,paste,4);
    input(&a,0x1d,0,9500);input(&a,0x42,0,9501);input(&a,0x42,1,9502);input(&a,0x1d,1,9503);
    int ctrl[]={0x1d,-0x1d};expect(&a,ctrl,2);
    // Simulated backpressure: a consumed prefix is never emitted again on retry.
    unsigned accepted=0;while(input(&a,0x24,0,10000)) ++accepted;
    CHECK(accepted>100 && a.count==accepted);KgConsume(&a,1);CHECK(input(&a,0x24,1,10100));
    KgPacket out[KG_CAPACITY];unsigned n=KgPeek(&a,out,KG_CAPACITY);CHECK(n==accepted && out[n-1].flags==KG_BREAK);
    KgConsume(&a,n);CHECK(!a.down && !a.count && !KgDeadline(&a));
    printf("PASS: %u native gesture assertions\n",checks);
    return 0;
}

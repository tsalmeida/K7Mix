/* kac_piano_reference.c - the kac-piano-1 synth profile, as the games run it.
 *
 * A standalone copy of rwm_midi_load / rwm_midi_render_sample from Knife and
 * Card's kac_core/kac_tapes.c and Running Wild's frontend/sdl/music.c, reading a
 * Standard MIDI File and writing the mono signed 16-bit samples the games' MIDI
 * deck produces ((Sint16)(sample * 32767)), little-endian, to a file.
 *
 * It is the reference the K7 Mix port (src/K7Mix.Core/KacPiano.cs) is tested
 * against, sample for sample (tests/K7Mix.Tests/MidiTrackTests.cs), and the
 * normative text of the profile together with documents/formats/playback-profile.md.
 *
 *   clang -O2 -o kac_piano_reference.exe kac_piano_reference.c
 *   kac_piano_reference piece.mid out.raw
 *
 * C89. No SDL: Uint32 is unsigned int here, as it is on every platform the games
 * build for. */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

typedef unsigned int Uint32;
typedef unsigned short Uint16;
typedef short Sint16;

#define RWM_SAMPLE_RATE 44100
#define RWM_TWO_PI 6.28318530717958647692
#define RWM_RAW_TEMPO 0
#define RWM_RAW_NOTE_OFF 1
#define RWM_RAW_NOTE_ON 2
#define RWM_MIDI_VOLUME 0.55
#define RWM_MIDI_PERCUSSION 9   /* General MIDI channel 10: silent */

typedef struct { Uint32 sample_time; unsigned char note, velocity, note_on; } PbEvent;
typedef struct { Uint32 tick, sequence, tempo; unsigned char kind, note, velocity; } RawEvent;
typedef struct {
    int active, releasing;
    unsigned char note;
    double phase, phase_step, level, brightness;
    Uint32 age_samples;
} Voice;
typedef struct {
    PbEvent *events;
    int event_count, active, next_event_index;
    Uint32 total_samples, playhead_samples;
    Voice voices[24];
} Player;

static Uint16 be16(const unsigned char *d) { return (Uint16)((d[0] << 8) | d[1]); }
static Uint32 be32(const unsigned char *d)
{
    return ((Uint32)d[0] << 24) | ((Uint32)d[1] << 16) | ((Uint32)d[2] << 8) | (Uint32)d[3];
}

static int raw_cmp(const void *a, const void *b)
{
    const RawEvent *l = (const RawEvent *)a, *r = (const RawEvent *)b;
    if (l->tick != r->tick) return l->tick < r->tick ? -1 : 1;
    if (l->kind != r->kind) return l->kind < r->kind ? -1 : 1;
    if (l->sequence != r->sequence) return l->sequence < r->sequence ? -1 : 1;
    return 0;
}

static Uint32 vlq(const unsigned char *data, Uint32 len, Uint32 *cur, int *ok)
{
    Uint32 value = 0;
    int i;
    *ok = 0;
    if (*cur >= len) return 0;
    for (i = 0; i < 4 && *cur < len; ++i) {
        unsigned char byte = data[(*cur)++];
        value = (value << 7) | (Uint32)(byte & 0x7F);
        if ((byte & 0x80) == 0) { *ok = 1; return value; }
    }
    return value;
}

static int load(const unsigned char *data, Uint32 size, Player *p)
{
    RawEvent *raw = NULL;
    int raw_count = 0, raw_cap = 0, t, i;
    Uint32 cursor, sequence = 0, current_tick = 0, tempo = 500000, total = 0;
    Uint16 track_count, division;
    double sample_time_d = 0.0;

    memset(p, 0, sizeof(*p));
    if (size < 14 || memcmp(data, "MThd", 4) != 0 || be32(data + 4) < 6) return 0;
    track_count = be16(data + 10);
    division = be16(data + 12);
    if ((division & 0x8000) != 0 || division == 0) return 0;
    cursor = 8 + be32(data + 4);

    for (t = 0; t < (int)track_count; ++t) {
        Uint32 end, tick = 0, length;
        unsigned char running = 0;
        if (cursor + 8 > size || memcmp(data + cursor, "MTrk", 4) != 0) break;
        length = be32(data + cursor + 4);
        cursor += 8;
        if (cursor + length > size) break;
        end = cursor + length;
        while (cursor < end) {
            int ok;
            unsigned char status;
            Uint32 delta = vlq(data, end, &cursor, &ok);
            if (!ok || cursor >= end) { cursor = end; break; }
            tick += delta;
            status = data[cursor];
            if (status < 0x80) {
                if (running == 0) { cursor = end; break; }
                status = running;
            } else {
                cursor++;
                if (status < 0xF0) running = status;
            }
            if (status == 0xFF) {
                unsigned char type;
                Uint32 mlen;
                if (cursor >= end) break;
                type = data[cursor++];
                mlen = vlq(data, end, &cursor, &ok);
                if (!ok || cursor + mlen > end) { cursor = end; break; }
                if (type == 0x51 && mlen == 3) {
                    if (raw_count >= raw_cap) {
                        raw_cap = raw_cap ? raw_cap * 2 : 128;
                        raw = (RawEvent *)realloc(raw, (size_t)raw_cap * sizeof(*raw));
                    }
                    raw[raw_count].tick = tick;
                    raw[raw_count].sequence = sequence++;
                    raw[raw_count].kind = RWM_RAW_TEMPO;
                    raw[raw_count].note = 0;
                    raw[raw_count].velocity = 0;
                    raw[raw_count].tempo = ((Uint32)data[cursor] << 16) |
                        ((Uint32)data[cursor + 1] << 8) | (Uint32)data[cursor + 2];
                    raw_count++;
                }
                cursor += mlen;
                continue;
            }
            if (status == 0xF0 || status == 0xF7) {
                Uint32 slen = vlq(data, end, &cursor, &ok);
                if (!ok || cursor + slen > end) { cursor = end; break; }
                cursor += slen;
                continue;
            }
            switch (status & 0xF0) {
                case 0x80:
                case 0x90: {
                    unsigned char note, velocity;
                    if (cursor + 2 > end) { cursor = end; break; }
                    note = data[cursor++];
                    velocity = data[cursor++];
                    if ((status & 0x0F) == RWM_MIDI_PERCUSSION) break;
                    if (raw_count >= raw_cap) {
                        raw_cap = raw_cap ? raw_cap * 2 : 128;
                        raw = (RawEvent *)realloc(raw, (size_t)raw_cap * sizeof(*raw));
                    }
                    raw[raw_count].tick = tick;
                    raw[raw_count].sequence = sequence++;
                    raw[raw_count].kind = (unsigned char)(((status & 0xF0) == 0x80 || velocity == 0)
                        ? RWM_RAW_NOTE_OFF : RWM_RAW_NOTE_ON);
                    raw[raw_count].note = note;
                    raw[raw_count].velocity = velocity;
                    raw[raw_count].tempo = 0;
                    raw_count++;
                } break;
                case 0xA0: case 0xB0: case 0xE0:
                    if (cursor + 2 > end) cursor = end; else cursor += 2;
                    break;
                case 0xC0: case 0xD0:
                    if (cursor + 1 > end) cursor = end; else cursor += 1;
                    break;
                default:
                    cursor = end;
                    break;
            }
        }
    }
    if (raw_count <= 0) { free(raw); return 0; }
    qsort(raw, (size_t)raw_count, sizeof(RawEvent), raw_cmp);
    p->events = (PbEvent *)malloc((size_t)raw_count * sizeof(PbEvent));
    for (i = 0; i < raw_count; ++i) {
        Uint32 delta = raw[i].tick - current_tick, st;
        if (delta > 0) {
            sample_time_d += ((double)delta * (double)tempo * (double)RWM_SAMPLE_RATE) /
                (1000000.0 * (double)division);
            current_tick = raw[i].tick;
        }
        st = (Uint32)(sample_time_d + 0.5);
        if (raw[i].kind == RWM_RAW_TEMPO) {
            if (raw[i].tempo > 0) tempo = raw[i].tempo;
            continue;
        }
        p->events[p->event_count].sample_time = st;
        p->events[p->event_count].note = raw[i].note;
        p->events[p->event_count].velocity = raw[i].velocity;
        p->events[p->event_count].note_on = (unsigned char)(raw[i].kind == RWM_RAW_NOTE_ON);
        p->event_count++;
        if (st > total) total = st;
    }
    free(raw);
    if (p->event_count <= 0) return 0;
    p->total_samples = total + (Uint32)((double)RWM_SAMPLE_RATE * 2.0);
    p->active = 1;
    return 1;
}

static void note_off(Player *p, unsigned char note)
{
    int i;
    for (i = 0; i < 24; ++i)
        if (p->voices[i].active && p->voices[i].note == note) p->voices[i].releasing = 1;
}

static void note_on(Player *p, unsigned char note, unsigned char velocity)
{
    int i, slot = -1;
    double freq;
    for (i = 0; i < 24; ++i) if (!p->voices[i].active) { slot = i; break; }
    if (slot < 0) slot = 0;
    freq = 440.0 * pow(2.0, ((double)note - 69.0) / 12.0);
    p->voices[slot].active = 1;
    p->voices[slot].releasing = 0;
    p->voices[slot].note = note;
    p->voices[slot].phase = 0.0;
    p->voices[slot].phase_step = freq / (double)RWM_SAMPLE_RATE;
    p->voices[slot].level = 0.035 + ((double)velocity / 127.0) * 0.09;
    p->voices[slot].brightness = 1.0;
    p->voices[slot].age_samples = 0;
}

static double render_sample(Player *p)
{
    double mixed = 0.0;
    int i;
    while (p->next_event_index < p->event_count &&
           p->events[p->next_event_index].sample_time <= p->playhead_samples) {
        PbEvent *ev = &p->events[p->next_event_index++];
        if (ev->note_on) note_on(p, ev->note, ev->velocity);
        else note_off(p, ev->note);
    }
    for (i = 0; i < 24; ++i) {
        Voice *v = &p->voices[i];
        double phase, attack, gain, sample;
        if (!v->active) continue;
        phase = v->phase * RWM_TWO_PI;
        attack = (v->age_samples < 220U) ? ((double)v->age_samples / 220.0) : 1.0;
        gain = v->level * attack * (0.45 + v->brightness * 0.55);
        sample = sin(phase) * 0.72 + sin(phase * 2.0) * 0.2 + sin(phase * 3.0) * 0.08;
        mixed += sample * gain;
        v->phase += v->phase_step;
        if (v->phase >= 1.0) v->phase -= floor(v->phase);
        v->age_samples++;
        if (v->releasing) { v->level *= 0.9965; v->brightness *= 0.9930; }
        else { v->level *= 0.99992; v->brightness *= 0.9995; }
        if (v->level < 0.00015 || v->brightness < 0.00015) memset(v, 0, sizeof(*v));
    }
    p->playhead_samples++;
    if (p->next_event_index >= p->event_count && p->playhead_samples >= p->total_samples) {
        int any = 0;
        for (i = 0; i < 24; ++i) if (p->voices[i].active) { any = 1; break; }
        if (!any) p->active = 0;
    }
    if (mixed > 1.0) mixed = 1.0;
    else if (mixed < -1.0) mixed = -1.0;
    return mixed * RWM_MIDI_VOLUME;
}

int main(int argc, char **argv)
{
    FILE *in, *out;
    long size;
    unsigned char *data;
    Player p;
    if (argc != 3) {
        fprintf(stderr, "usage: kac_piano_reference piece.mid out.raw\n");
        return 2;
    }
    in = fopen(argv[1], "rb");
    if (!in) return 1;
    fseek(in, 0, SEEK_END);
    size = ftell(in);
    fseek(in, 0, SEEK_SET);
    data = (unsigned char *)malloc((size_t)size);
    if (fread(data, 1, (size_t)size, in) != (size_t)size) return 1;
    fclose(in);
    if (!load(data, (Uint32)size, &p)) { fprintf(stderr, "not playable\n"); return 1; }
    out = fopen(argv[2], "wb");
    if (!out) return 1;
    while (p.active) {
        Sint16 v = (Sint16)(render_sample(&p) * 32767.0);
        unsigned char le[2];
        le[0] = (unsigned char)(v & 0xFF);
        le[1] = (unsigned char)((v >> 8) & 0xFF);
        fwrite(le, 1, 2, out);
    }
    fclose(out);
    printf("total_samples=%u\n", p.total_samples);
    return 0;
}

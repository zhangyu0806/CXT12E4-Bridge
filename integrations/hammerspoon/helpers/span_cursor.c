// Optional Hammerspoon extension. One hide owns exactly one corresponding show.
// No input interception, cursor disassociation, or focus changes.
#include <CoreFoundation/CoreFoundation.h>
#include <CoreGraphics/CoreGraphics.h>
#include <LuaSkin/lua.h>
#include <LuaSkin/lauxlib.h>
#include <dispatch/dispatch.h>
#include <dlfcn.h>
#include <pthread.h>
#include <stdbool.h>
#include <time.h>
#include <unistd.h>

// Quartz normally ignores background requests. Resolve these non-public
// WindowServer functions at runtime and touch only our own connection.
typedef int (*Connection)(void);
typedef CGError (*CopyProperty)(int, int, CFStringRef, CFTypeRef *);
typedef CGError (*SetProperty)(int, int, CFStringRef, CFTypeRef);

typedef struct {
    int connection;
    SetProperty set;
    CFTypeRef previous;
    CGDirectDisplayID display;
    dispatch_semaphore_t stop;
    pthread_t thread;
    bool running, signalled, hidden, changed;
} Cursor;

// Only the Lua thread reads this slot. Join the previous cleanup before
// borrowing the same connection again, including across a quick reload.
static Cursor *active;

static void restore(Cursor *c) {
    if (c->hidden) {
        CGDisplayShowCursor(c->display);
        c->hidden = false;
        // Show is asynchronous. Resetting background cursor control in the
        // same turn can suppress the reveal until the next focus change.
        // Wait off the Lua thread. The legacy visibility query is optional
        // and always bounded; never issue an extra show to force visibility.
        if (c->changed) {
            boolean_t (*visible)(void) = dlsym(RTLD_DEFAULT, "CGCursorIsVisible");
            uint64_t start = clock_gettime_nsec_np(CLOCK_MONOTONIC_RAW);
            while ((!visible || !visible()) &&
                   clock_gettime_nsec_np(CLOCK_MONOTONIC_RAW) - start < 50 * NSEC_PER_MSEC)
                usleep(2000);
        }
    }
    if (c->changed) {
        c->set(c->connection, c->connection, CFSTR("SetsCursorInBackground"),
               c->previous ? c->previous : kCFBooleanFalse);
        c->changed = false;
    }
    if (c->previous) {
        CFRelease(c->previous);
        c->previous = NULL;
    }
}

// No Lua access here. A stalled event loop must not leave the pointer hidden.
static void *watchdog(void *arg) {
    Cursor *c = arg;
    dispatch_semaphore_wait(c->stop, dispatch_time(DISPATCH_TIME_NOW, 1500 * NSEC_PER_MSEC));
    restore(c);
    return NULL;
}

static void signalRelease(Cursor *c) {
    if (c->running && !c->signalled) {
        c->signalled = true;
        dispatch_semaphore_signal(c->stop);
    }
}

static void closeCursor(Cursor *c) {
    if (c->running) {
        signalRelease(c);
        pthread_join(c->thread, NULL); // worker finished before any access to its fields
        c->running = false;
    }
    if (active == c) active = NULL;
    restore(c);
    if (c->stop) {
        dispatch_release(c->stop);
        c->stop = NULL;
    }
}

static int release(lua_State *L) {
    signalRelease(lua_touserdata(L, lua_upvalueindex(1)));
    return 0;
}

static int collect(lua_State *L) {
    closeCursor(luaL_checkudata(L, 1, "cxt.span_cursor"));
    return 0;
}

static int acquire(lua_State *L) {
    if (active && !active->signalled) return 0;
    if (active) closeCursor(active);
    Connection current = (Connection)dlsym(RTLD_DEFAULT, "_CGSDefaultConnection");
    CopyProperty copy = (CopyProperty)dlsym(RTLD_DEFAULT, "CGSCopyConnectionProperty");
    SetProperty set = (SetProperty)dlsym(RTLD_DEFAULT, "CGSSetConnectionProperty");
    if (!current || !copy || !set) return 0;
    Cursor *c = lua_newuserdatauv(L, sizeof(*c), 0);
    *c = (Cursor){.display=CGMainDisplayID(), .connection=current(), .set=set};
    luaL_setmetatable(L, "cxt.span_cursor");
    lua_pushcclosure(L, release, 1);
    int id = c->connection;
    if (!id || copy(id, id, CFSTR("SetsCursorInBackground"), &c->previous) != kCGErrorSuccess)
        goto fail;
    if (c->previous != kCFBooleanTrue) {
        if (set(id, id, CFSTR("SetsCursorInBackground"), kCFBooleanTrue) != kCGErrorSuccess)
            goto fail;
        c->changed = true;
    }
    c->stop = dispatch_semaphore_create(0);
    if (!c->stop || CGDisplayHideCursor(c->display) != kCGErrorSuccess) goto fail;
    c->hidden = true;
    if (pthread_create(&c->thread, NULL, watchdog, c) != 0) goto fail;
    c->running = true;
    active = c;
    return 1;
fail:
    closeCursor(c);
    return 0;
}

int luaopen_span_cursor(lua_State *L) {
    luaL_newmetatable(L, "cxt.span_cursor");
    lua_pushcfunction(L, collect);
    lua_setfield(L, -2, "__gc");
    lua_pop(L, 1);
    lua_pushcfunction(L, acquire);
    return 1;
}

#include <stdint.h>
#include <stddef.h>

/* Ghostship's F3D structures on its 64-bit, floating-point GBI builds. */
typedef struct { uintptr_t w0, w1; } Gfx;
typedef float Matrix[4][4];
typedef struct {
    float position[3];
    uint16_t flag;
    int16_t uv[2];
    uint8_t color[4];
    uint16_t padding;
} Vertex;

#ifdef _WIN32
#define IMPORT __declspec(dllimport)
#define EXPORT __declspec(dllexport)
#else
#define IMPORT
#define EXPORT __attribute__((visibility("default")))
#endif

IMPORT extern Gfx *gGfxPool;
IMPORT extern Gfx *gDisplayListHead;
IMPORT extern unsigned char *gGfxPoolEnd;
IMPORT extern int16_t gCurrLevelNum;
IMPORT extern int32_t RenderGamePostID;
IMPORT void *ResourceGetDataByName(const char *name);
IMPORT size_t ResourceGetSizeByName(const char *name);
IMPORT int64_t EventSystemRegisterListener(int32_t event, void (*callback)(void *), int priority,
                                           const char *file, int line);
IMPORT void EventSystemUnregisterListener(int32_t event, int64_t listener);

typedef struct {
    int parent;
    float origin[3], offset[3], basis[3][3];
} Bone;
typedef struct {
    int16_t bind[3], fallback[3];
    uint8_t joint[4], weight[4];
} BindVertex;
typedef struct { const char *path; int bone; void *data; } Draw;
typedef struct { const char *path; size_t count; const BindVertex *bind; Vertex *data; } Batch;

/* GENERATED RIG DATA */

#define COUNT(array) (sizeof(array) / sizeof((array)[0]))
enum { G_MTX = 1, G_DL = 6, GFX_POOL_SIZE = 6400, EVENT_PRIORITY_NORMAL = 1 };
typedef struct { float basis[3][3], origin[3]; } Transform;

static int64_t listener;
static int deformed;
static int draws_loaded, vertices_loaded;
static int last_level = -1;

static float dot(const float a[3], const float b[3]) {
    return a[0]*b[0] + a[1]*b[1] + a[2]*b[2];
}

static int load_draws(void) {
    if (draws_loaded)
        return 1;
    for (size_t i = 0; i < COUNT(draws); ++i) {
        draws[i].data = ResourceGetDataByName(draws[i].path);
        if (!draws[i].data)
            return 0;
    }
    draws_loaded = 1;
    return 1;
}

static int load_vertices(void) {
    if (vertices_loaded)
        return 1;
    for (size_t i = 0; i < COUNT(batches); ++i) {
        batches[i].data = ResourceGetDataByName(batches[i].path);
        if (!batches[i].data || ResourceGetSizeByName(batches[i].path) != batches[i].count * sizeof(Vertex))
            return 0;
    }
    vertices_loaded = 1;
    return 1;
}

static int find_matrices(Gfx *commands[BONE_COUNT]) {
    if (!gGfxPool || !gDisplayListHead || !gGfxPoolEnd)
        return 0;
    uintptr_t pool_end = (uintptr_t)(gGfxPool + GFX_POOL_SIZE);
    uintptr_t matrix_start = (uintptr_t)gGfxPoolEnd;
    if (gDisplayListHead <= gGfxPool || (uintptr_t)gDisplayListHead > matrix_start ||
        matrix_start > pool_end - sizeof(Matrix))
        return 0;

    int found = 0;
    for (Gfx *cmd = gGfxPool + 1; cmd < gDisplayListHead; ++cmd) {
        if ((uint32_t)cmd->w0 >> 24 != G_DL || (uint32_t)cmd[-1].w0 >> 24 != G_MTX)
            continue;
        for (size_t i = 0; i < COUNT(draws); ++i) {
            if (cmd->w1 != (uintptr_t)draws[i].data)
                continue;
            uintptr_t matrix = cmd[-1].w1;
            if (matrix < matrix_start || matrix > pool_end - sizeof(Matrix) || matrix % sizeof(float))
                return 0;
            int bone = draws[i].bone;
            if (commands[bone])
                return 0;
            commands[bone] = cmd - 1;
            ++found;
            break;
        }
    }
    return found == BONE_COUNT;
}

static float lowest_foot(const Transform transforms[BONE_COUNT]) {
    float left = transforms[LEFT_FOOT].origin[0];
    float right = transforms[RIGHT_FOOT].origin[0];
    return left < right ? left : right;
}

static int retarget(Gfx *const commands[BONE_COUNT], Transform skin[BONE_COUNT]) {
    const Matrix *root = (const Matrix *)commands[0]->w1;
    float squared_scale[3];
    for (int axis = 0; axis < 3; ++axis) {
        squared_scale[axis] = dot((*root)[axis], (*root)[axis]);
        if (!(squared_scale[axis] > .000001f))
            return 0;
    }

    Transform native[BONE_COUNT], pose[BONE_COUNT];
    for (int b = 0; b < BONE_COUNT; ++b) {
        const Bone *bone = &bones[b];
        const Matrix *matrix = (const Matrix *)commands[b]->w1;
        float difference[3];
        for (int axis = 0; axis < 3; ++axis)
            difference[axis] = (*matrix)[3][axis] - (*root)[3][axis];

        for (int axis = 0; axis < 3; ++axis) {
            native[b].origin[axis] = dot(difference, (*root)[axis]) / squared_scale[axis];
            for (int row = 0; row < 3; ++row)
                pose[b].basis[row][axis] = dot((*matrix)[row], (*root)[axis]) / squared_scale[axis];

            float center = 0;
            if (bone->parent >= 0) {
                const Transform *parent = &pose[bone->parent];
                center = parent->origin[axis];
                for (int row = 0; row < 3; ++row)
                    center += bone->offset[row] * parent->basis[row][axis];
            }
            pose[b].origin[axis] = center;
        }
    }

    /* Match the animated foot height so longer legs keep their floor contact. */
    float lift = lowest_foot(native) - lowest_foot(pose);
    if (lift > 70) lift = 70;
    if (lift < -70) lift = -70;
    for (int b = 0; b < BONE_COUNT; ++b) {
        const Bone *bone = &bones[b];
        for (int axis = 0; axis < 3; ++axis) {
            float offset = pose[b].origin[axis] + (axis == 0 ? lift : 0);
            for (int row = 0; row < 3; ++row) {
                float direction = 0;
                for (int k = 0; k < 3; ++k)
                    direction += bone->basis[row][k] * pose[b].basis[k][axis];
                skin[b].basis[row][axis] = direction;
                offset -= bone->origin[row] * direction;
            }
            skin[b].origin[axis] = offset;
        }
    }
    return 1;
}

static void update_vertices(const Transform *skin) {
    for (size_t i = 0; i < COUNT(batches); ++i) {
        Batch *batch = &batches[i];
        for (size_t j = 0; j < batch->count; ++j) {
            const BindVertex *source = &batch->bind[j];
            Vertex *target = &batch->data[j];
            float position[3] = {0};
            unsigned int total = 0;
            if (skin) {
                for (int channel = 0; channel < 4; ++channel) {
                    unsigned int weight = source->weight[channel];
                    if (!weight)
                        continue;
                    const Transform *bone = &skin[source->joint[channel]];
                    for (int axis = 0; axis < 3; ++axis) {
                        float point = bone->origin[axis];
                        for (int row = 0; row < 3; ++row)
                            point += source->bind[row] * bone->basis[row][axis];
                        position[axis] += weight * point;
                    }
                    total += weight;
                }
            }
            for (int axis = 0; axis < 3; ++axis)
                target->position[axis] = total ? position[axis] / total : source->fallback[axis];
        }
    }
    deformed = skin != NULL;
}

static void render_avatar(void *event) {
    (void)event;
    Gfx *commands[BONE_COUNT] = {0};
    Transform skin[BONE_COUNT];
    // Level loads can replace cached resource objects. Refresh the pointers
    // before touching geometry in the incoming scene.
    if (last_level != gCurrLevelNum) {
        last_level = gCurrLevelNum;
        draws_loaded = vertices_loaded = 0;
    }
    // Title and file-selection scenes have no articulated Mario. Leave
    // their startup and renderer initialization independent of this mod.
    if (gCurrLevelNum < 4 || !load_draws())
        return;
    if (!find_matrices(commands) || !retarget(commands, skin)) {
        if (deformed && load_vertices()) update_vertices(NULL);
        return;
    }

    if (!load_vertices())
        return;
    update_vertices(skin);
    /* Every part shares the same space, including vertices on material boundaries. */
    for (int b = 1; b < BONE_COUNT; ++b)
        commands[b]->w1 = commands[0]->w1;
}

EXPORT void ModInit(void) {
    listener = EventSystemRegisterListener(RenderGamePostID, render_avatar, EVENT_PRIORITY_NORMAL, __FILE__, __LINE__);
}

EXPORT void ModExit(void) {
    EventSystemUnregisterListener(RenderGamePostID, listener);
}

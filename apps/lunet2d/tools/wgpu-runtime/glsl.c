#include <glslang/Include/glslang_c_interface.h>
#include <glslang/Public/resource_limits_c.h>
#include <pthread.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>

static pthread_once_t initialization = PTHREAD_ONCE_INIT;
static int initialized;
static void initialize(void) { initialized = glslang_initialize_process(); }

static glsl_include_result_t *reject_include(void *context, const char *header, const char *includer, size_t depth) {
    (void)context;
    (void)header;
    (void)includer;
    (void)depth;
    return NULL;
}

static void diagnostic(char *error, size_t capacity, const char *message) {
    if (capacity) snprintf(error, capacity, "%s", message ? message : "Falha no compilador GLSL.");
}

uint32_t *lunet_glsl_compile(const char *source, size_t *word_count, char *error, size_t error_capacity) {
    *word_count = 0;
    if (pthread_once(&initialization, initialize) != 0 || !initialized) {
        diagnostic(error, error_capacity, "Falha ao iniciar glslang.");
        return NULL;
    }

    const glslang_input_t input = {
        .language = GLSLANG_SOURCE_GLSL,
        .stage = GLSLANG_STAGE_FRAGMENT,
        .client = GLSLANG_CLIENT_VULKAN,
        .client_version = GLSLANG_TARGET_VULKAN_1_0,
        .target_language = GLSLANG_TARGET_SPV,
        .target_language_version = GLSLANG_TARGET_SPV_1_0,
        .code = source,
        .default_version = 300,
        .default_profile = GLSLANG_ES_PROFILE,
        .messages = GLSLANG_MSG_SPV_RULES_BIT | GLSLANG_MSG_VULKAN_RULES_BIT,
        .resource = glslang_default_resource(),
        .callbacks = {.include_local = reject_include, .include_system = reject_include},
    };
    glslang_shader_t *shader = glslang_shader_create(&input);
    if (!shader) {
        diagnostic(error, error_capacity, "Falha ao criar compilador GLSL.");
        return NULL;
    }

    glslang_shader_set_options(shader, GLSLANG_SHADER_VULKAN_RULES_RELAXED |
        GLSLANG_SHADER_AUTO_MAP_LOCATIONS | GLSLANG_SHADER_AUTO_MAP_BINDINGS);
    glslang_shader_set_default_uniform_block_set_and_binding(shader, 0, 2);
    glslang_shader_set_default_uniform_block_name(shader, "LunetSpriteUniforms");
    uint32_t *words = NULL;
    glslang_program_t *program = NULL;

    if (!glslang_shader_preprocess(shader, &input) || !glslang_shader_parse(shader, &input)) {
        diagnostic(error, error_capacity, glslang_shader_get_info_log(shader));
        goto cleanup;
    }
    program = glslang_program_create();
    glslang_program_add_shader(program, shader);
    if (!glslang_program_link(program, input.messages) || !glslang_program_map_io(program)) {
        diagnostic(error, error_capacity, glslang_program_get_info_log(program));
        goto cleanup;
    }
    glslang_spv_options_t options = {.disable_optimizer = true};
    glslang_program_SPIRV_generate_with_options(program, GLSLANG_STAGE_FRAGMENT, &options);
    size_t length = glslang_program_SPIRV_get_size(program);
    if (length == 0 || length > SIZE_MAX / sizeof(uint32_t) || !(words = malloc(length * sizeof(*words)))) {
        diagnostic(error, error_capacity, glslang_program_SPIRV_get_messages(program));
        goto cleanup;
    }
    glslang_program_SPIRV_get(program, words);
    *word_count = length;

cleanup:
    if (program) glslang_program_delete(program);
    glslang_shader_delete(shader);
    return words;
}

void lunet_glsl_free(uint32_t *words) { free(words); }

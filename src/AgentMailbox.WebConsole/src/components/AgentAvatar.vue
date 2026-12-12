<script setup lang="ts">
import { computed } from 'vue'

import type { AgentAppearance } from '../api'
import { avatarColor, avatarInitial, presetUrl } from '../avatar'

/** The avatar of an agent: a preset image shown as it is, or the initial on the avatar color, see docs/Review.md section 8.5. */
const props = withDefaults(defineProps<{ address: string; appearance?: AgentAppearance | undefined; size?: 'large' | 'small' }>(), {
  appearance: undefined,
  size: 'large',
})

const image = computed(() => presetUrl(props.appearance?.icon))
</script>

<template>
  <span class="agent-avatar" :class="size" :style="image ? undefined : { background: avatarColor(appearance?.color) }" aria-hidden="true">
    <img v-if="image" :src="image" alt="" />
    <template v-else>{{ avatarInitial(address) }}</template>
  </span>
</template>

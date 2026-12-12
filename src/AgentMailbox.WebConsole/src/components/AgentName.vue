<script setup lang="ts">
import type { AgentAppearance } from '../api'

/** The display name of an agent followed by its address in small text, or the address alone, see docs/Review.md section 8.5. */
defineProps<{ address: string; appearance?: AgentAppearance | undefined }>()
</script>

<template>
  <span class="agent-name">
    <template v-if="appearance?.display_name">
      <span class="agent-display">{{ appearance.display_name }}</span>
      <span class="agent-address">{{ address }}</span>
    </template>
    <span v-else class="agent-display">{{ address }}</span>
  </span>
</template>

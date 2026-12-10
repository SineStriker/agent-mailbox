<script setup lang="ts">
const password = defineModel<string>({ required: true })
</script>

<template>
  <label class="card">
    Your password, required for every change on this page
    <input v-model="password" type="password" autocomplete="current-password" />
  </label>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { useRoute, useRouter } from 'vue-router'

import { lastPage, listQuery, pageSizes, queryText, readPaging } from '../paging'

const props = defineProps<{
  /** The number of records of the list. */
  total: number
  /** The names of the query parameters that hold the filters of the list, which a page change keeps. */
  filters?: string[]
}>()

const route = useRoute()
const router = useRouter()
const paging = computed(() => readPaging(route.query))
const current = computed(() => Math.min(paging.value.page, lastPage(props.total, paging.value.size)))

function filters(): Record<string, string> {
  return Object.fromEntries((props.filters ?? []).map((name) => [name, queryText(route.query, name)]))
}

function go(page: number, size: number) {
  void router.push({ query: listQuery({ page, size }, filters()) })
}
</script>

<template>
  <div v-if="total > 0" class="list-pager">
    <el-pagination
      background
      layout="total, sizes, prev, pager, next, jumper"
      :total="total"
      :current-page="current"
      :page-size="paging.size"
      :page-sizes="[...pageSizes]"
      @current-change="(page: number) => go(page, paging.size)"
      @size-change="(size: number) => go(1, size)"
    />
  </div>
</template>

import { ElMessageBox } from 'element-plus'

import { i18n } from '../i18n'

/** Asks for confirmation of a destructive action. Returns whether the user confirmed. */
export async function confirmAction(message: string): Promise<boolean> {
  try {
    await ElMessageBox.confirm(message, i18n.global.t('common.confirm'), { type: 'warning' })
    return true
  } catch {
    return false
  }
}

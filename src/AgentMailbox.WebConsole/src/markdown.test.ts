import { describe, expect, it } from 'vitest'

import { renderMarkdown } from './markdown'

describe('renderMarkdown', () => {
  it('renders emphasis, code, lists, tables and line breaks', () => {
    const html = renderMarkdown('**bold** and `code`\nnext line\n\n- item\n\n| a | b |\n|---|---|\n| 1 | 2 |\n\n~~gone~~')

    expect(html).toContain('<strong>bold</strong>')
    expect(html).toContain('<code>code</code>')
    expect(html).toContain('<br>')
    expect(html).toContain('<li>item</li>')
    expect(html).toContain('<table>')
    expect(html).toContain('<s>gone</s>')
  })

  it('shows raw HTML as text', () => {
    const html = renderMarkdown('<script>alert(1)</script><img src=x onerror=alert(1)>')

    expect(html).not.toContain('<script')
    expect(html).not.toContain('<img')
    expect(html).toContain('&lt;script&gt;')
  })

  it('renders only http and https links, in a new window without the referrer', () => {
    expect(renderMarkdown('[ok](https://example.org/a)')).toContain(
      '<a href="https://example.org/a" target="_blank" rel="noopener noreferrer nofollow">ok</a>',
    )
    expect(renderMarkdown('see https://example.org')).toContain('href="https://example.org"')
    for (const url of ['javascript:alert(1)', 'data:text/html,x', 'file:///etc/passwd', '/console/admin', 'mailto:a@b']) {
      expect(renderMarkdown(`[x](${url})`)).not.toContain('<a')
    }
  })

  it('renders an image as a link and loads nothing', () => {
    const html = renderMarkdown('![chart](https://example.org/c.png) ![](https://example.org/d.png) ![x](javascript:alert(1))')

    expect(html).not.toContain('<img')
    expect(html).toContain('<a href="https://example.org/c.png" target="_blank" rel="noopener noreferrer nofollow">chart</a>')
    expect(html).toContain('>https://example.org/d.png</a>')
    // A rejected address is shown as text, never as an attribute.
    expect(html).not.toContain('href="javascript')
    expect(html).toContain('![x](javascript:alert(1))')
  })
})

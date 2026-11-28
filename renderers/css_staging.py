"""Stage GTK entry CSS without altering comments, strings, or source line counts."""
import re
from pathlib import Path


# Match comments and strings before URL/import syntax, so only actual CSS tokens are rewritten.
TOKENS = re.compile(
    r'(?P<comment>/\*[\s\S]*?\*/)|(?P<import>@import\s+(?P<iq>[\'\"])(?P<it>[^\'\"\n]+)(?P=iq))'
    r'|(?P<url>(?<![\w-])url\(\s*(?P<uq>[\'\"]?)(?P<ut>[^)\'\"\n]+)(?P=uq)\s*\))'
    r'|(?P<string>"(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])*\')', re.DOTALL)


def stage_css(text, folder):
    """Resolve supported relative URL/import tokens and preserve native source line mapping."""
    folder = Path(folder)

    def rewrite(match):
        value = match.group('it') if match.group('import') else match.group('ut')
        if value is None:
            return match.group(0)
        value = value.strip()
        if not value or '\\' in value or re.match(r'^(?:[a-zA-Z][\w+.-]*:|/|#)', value):
            return match.group(0)
        # Query/fragment semantics of relative URLs are deliberately left to GTK.
        if '#' in value or '?' in value:
            return match.group(0)
        replacement = ('@import ' if match.group('import') else '') + 'url("' + (folder / value).resolve().as_uri() + '")'
        return replacement + '\n' * match.group(0).count('\n')

    return TOKENS.sub(rewrite, text)

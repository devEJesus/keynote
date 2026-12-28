import sqlite3, sys, uuid, time, random

db = sys.argv[1]
con = sqlite3.connect(db)
con.create_function("plain_text", 1, lambda s: s)
con.execute("PRAGMA journal_mode=WAL")
now = 1767225600000
rnd = random.Random(1)
words = "plan budget meeting review ship release design notes idea task project weekly goal risk draft".split()

def uid():
    return str(uuid.uuid4())

def key(i):
    return "%08d" % i

def sentence():
    return " ".join(rnd.choice(words) for _ in range(rnd.randint(6, 18)))

pages = []
n = 0
for p in range(20):
    parent = uid()
    pages.append((parent, None, f"Area {p}", key(p)))
    for c in range(100):
        pages.append((uid(), parent, f"Note {p}-{c}", key(c)))
big = uid()
pages.append((big, None, "Big page", key(99)))

con.executemany(
    "INSERT INTO pages (id, parent_id, title, sort_key, created_at, updated_at, deleted_at, device_id, icon, is_favorite) "
    "VALUES (?,?,?,?,?,?,NULL,'seed',NULL,0)",
    [(i, p, t, k, now, now) for i, p, t, k in pages])

types = ["Paragraph", "Paragraph", "BulletedList", "Todo", "Heading", "Paragraph", "NumberedList", "Quote"]
blocks = []
def add(page, count):
    for b in range(count):
        t = types[b % len(types)]
        props = '{"checked":false}' if t == "Todo" else '{"level":2}' if t == "Heading" else "{}"
        blocks.append((uid(), page, t, sentence(), props, key(b)))

add(big, 3000)
for i, _, _, _ in pages:
    if i != big and rnd.random() < 0.5:
        add(i, 40)

con.executemany(
    "INSERT INTO blocks (id, page_id, parent_block_id, type, content, props, sort_key, created_at, updated_at, deleted_at, device_id) "
    "VALUES (?,?,NULL,?,?,?,?,?,?,NULL,'seed')",
    [(i, p, t, c, pr, k, now, now) for i, p, t, c, pr, k in blocks])
con.commit()
con.execute("PRAGMA wal_checkpoint(TRUNCATE)")
con.close()
print(len(pages), "pages,", len(blocks), "blocks, big page", big)

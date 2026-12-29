using System.Collections.Generic;
using Nucleus.Pure.Diagnostics;
using Xunit;

namespace Nucleus.Tests
{
    public class BookmarkBookTests
    {
        [Fact]
        public void HostAndClients_ShareOneNumbering_NewMatchStartsAtOne()
        {
            var book = new BookmarkBook();
            Assert.Equal(1, book.Add(new BookmarkRow { By = "host" }));
            Assert.Equal(2, book.Add(new BookmarkRow { By = "client" }));
            Assert.Equal(3, book.Add(new BookmarkRow { By = "host" }));
            Assert.Equal("client", book.Rows[1].By);

            book.Clear();
            Assert.Empty(book.Rows);
            Assert.Equal(1, book.Add(new BookmarkRow { By = "client" }));
        }

        [Fact]
        public void CopyLatest_NewestFirst_AndLimited()
        {
            var book = new BookmarkBook();
            for (int i = 0; i < BookmarkBook.ShownRows + 5; i++)
            {
                book.Add(new BookmarkRow());
            }
            var shown = new List<BookmarkRow>();
            book.CopyLatest(shown);
            Assert.Equal(BookmarkBook.ShownRows, shown.Count);
            Assert.Equal(BookmarkBook.ShownRows + 5, shown[0].Number);
            Assert.Equal(6, shown[shown.Count - 1].Number);
        }
    }
}

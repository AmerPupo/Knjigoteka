# Recommend books by genre, author and language, not machine learning

The original recommender trained an ML.NET model on books bought together. With few orders it had almost nothing to learn from, and nobody could explain its picks. We score books against what the customer bought, borrowed or rated highly: genre 50%, author 30%, language 20%. Every suggestion can then show its reason. Customers with no history see the top-rated books.

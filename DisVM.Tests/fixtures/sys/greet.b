implement Greet;

# docs/HOSTING.md H7: the library module loadtest loads through the host's module source.
Greet: module
{
	greet: fn(): string;
};

greet(): string
{
	return "hello from greet";
}

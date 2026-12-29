#!/usr/bin/env bash
# Usage: bash .github/second-try.sh <again.trx> <first.trx>...
#
# For each browser case that failed in a first-pass report and passed every
# time in the second, prints the "Passed on the second try" warning, carrying
# the first try's error so it can be read after a green run (HA-4109). A case
# that failed both times gets none. A second report that is missing (the host
# died) prints nothing. Core perl only: the CI image has no python3 or jq, and
# this runs under bash 3.2 on a Mac too.
set -euo pipefail

if [ "$#" -lt 1 ]; then
  echo "usage: second-try.sh <again.trx> <first.trx>..." >&2
  exit 2
fi

[ -f "$1" ] || exit 0

exec perl -CSD -e '
use strict;
use warnings;

sub slurp { my ($p) = @_; open(my $f, "<", $p) or return undef; local $/; my $t = <$f>; close $f; return $t; }

sub unxml {
  my ($s) = @_;
  $s =~ s/&#xD;/\r/g;
  $s =~ s/&#xA;/\n/g;
  $s =~ s/&lt;/</g;
  $s =~ s/&gt;/>/g;
  $s =~ s/&quot;/"/g;
  $s =~ s/&apos;/\x27/g;
  $s =~ s/&amp;/&/g;
  return $s;
}

# Every result in a report: [name, outcome, body]. A passed result is
# self-closing; a failed one holds its Output.
sub results {
  my ($text) = @_;
  my @out;
  while ($text =~ m{<UnitTestResult\b([^>]*?)(?:/>|>(.*?)</UnitTestResult>)}gs) {
    my ($attrs, $body) = ($1, defined $2 ? $2 : "");
    my ($name) = $attrs =~ /\btestName="([^"]*)"/ or next;
    my ($outcome) = $attrs =~ /\boutcome="([^"]*)"/;
    $name =~ s/\(.*//s;
    push @out, [unxml($name), defined $outcome ? $outcome : "", $body];
  }
  return @out;
}

my ($again, @firsts) = @ARGV;
my $second = slurp($again);
exit 0 unless defined $second;

my %again;
for my $r (results($second)) { push @{ $again{ $r->[0] } }, $r->[1]; }

my (%seen);
for my $first (@firsts) {
  my $text = slurp($first);
  next unless defined $text;
  for my $r (results($text)) {
    my ($name, $outcome, $body) = @$r;
    next unless $outcome eq "Failed";
    next if $seen{$name}++;
    my $tries = $again{$name} or next;
    next if grep { $_ ne "Passed" } @$tries;

    my ($message) = $body =~ m{<Message>(.*?)</Message>}s;
    my ($stack) = $body =~ m{<StackTrace>(.*?)</StackTrace>}s;
    my @parts = grep { defined $_ && length $_ } (defined $message ? unxml($message) : undef, defined $stack ? unxml($stack) : undef);
    my $error = join("\n", @parts);
    $error = substr($error, 0, 3000) if length $error > 3000;

    my $text_out = "$name\n$error";
    (my $escaped = $text_out) =~ s/%/%25/g;
    $escaped =~ s/\r/%0D/g;
    $escaped =~ s/\n/%0A/g;
    print "::warning title=Passed on the second try::$escaped\n";

    (my $plain = $text_out) =~ s/\r//g;
    print "| $_\n" for split /\n/, $plain, -1;
  }
}
' -- "$@"
